/*
 * guardian_mlsim: Guardian v2 learned-residual controller against a SIMULATED
 * plant, running in the real control architecture.
 *
 *   operator target --(simulated network: delay/jitter/loss/dropout)--> this process
 *   u_proposed = PID + bounded ML residual  --COMMAND (v1 IPC, unchanged)-->
 *   guardian_supervisor (unchanged)  --STATUS.applied_duty-->  simulated plant
 *
 * The supervisor's applied duty is the only thing that drives the plant.
 * Information age = now - generation time of the newest received target,
 * so 300 ms delay / dropout produce the v1 latched disarm.
 *
 *   guardian_mlsim [--mode pid|ml] [--hz 250] [--seconds 20] [--delay-ms 0]
 *                  [--jitter-ms 10] [--loss 0.01] [--delay-start 1.0] [--dropout-at S]
 *                  [--ml-fault-at S] [--ml-budget-us 500] [--load-threads N]
 *                  [--seed N] [--csv FILE] [--chid N] [--no-arm]
 *
 * Prints one JSON summary line (prefix "SUMMARY ") with inference timing
 * (median / p99 / max), deadline misses, fallbacks and tracking error.
 * Plant numbers are simulation; timing numbers are measured on this machine.
 */
#include <math.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "guardian_ipc.h"
#include "guardian_ml.h"
#include "guardian_msg.h"
#include "guardian_time.h"

#define MAX_PKTS 64
#define PKT_PERIOD_NS 20000000LL /* operator sends at 50 Hz */

typedef struct {
  double mass, damping, stiffness, wall, gain, tau, disturbance;
} plant_params_t;

typedef struct {
  double x, v, f;
} plant_state_t;

typedef struct {
  int64_t gen_ns, arrive_ns;
  float target;
} packet_t;

static uint64_t rng_state = 88172645463325252ull;
static double urand(void) { /* xorshift64*, deterministic per --seed */
  rng_state ^= rng_state >> 12;
  rng_state ^= rng_state << 25;
  rng_state ^= rng_state >> 27;
  return (double)((rng_state * 2685821657736338717ull) >> 11) * (1.0 / 9007199254740992.0);
}

static void plant_step(plant_state_t *s, const plant_params_t *p, double applied, double dt, double *fc_out) {
  s->f += dt * (p->gain * applied - s->f) / p->tau;
  const double pen = s->x - p->wall;
  const double fc = pen > 0.0 ? p->stiffness * pen : 0.0; /* hard contact */
  const double a = (s->f + p->disturbance - p->damping * s->v - fc) / p->mass;
  s->v += dt * a;
  s->x += dt * s->v;
  *fc_out = fc;
}

static volatile int load_run = 1;
static void *load_thread(void *arg) {
  (void)arg;
  volatile double acc = 0.0;
  while (load_run) {
    for (int i = 0; i < 100000; ++i) acc += sqrt((double)i);
  }
  return NULL;
}

static int cmp_i64(const void *a, const void *b) {
  const int64_t x = *(const int64_t *)a, y = *(const int64_t *)b;
  return (x > y) - (x < y);
}

static int send_rearm(guardian_connection_t *conn, uint32_t session, uint32_t seq, int64_t now,
                      int64_t echo, int64_t timeout) {
  guardian_command_msg_t m;
  memset(&m, 0, sizeof m);
  m.hdr.version = GUARDIAN_PROTOCOL_VERSION;
  m.hdr.type = GUARDIAN_MSG_REARM;
  m.hdr.session_id = session;
  m.hdr.sequence = seq;
  m.generated_at_ns = now;
  m.echo_generated_at_ns = echo;
  m.requested_duty = 0.0f;
  m.has_fresh_packet = 1;
  m.controller_alive = 1;
  guardian_status_msg_t st;
  size_t n = 0;
  if (guardian_send(conn, &m, sizeof m, &st, sizeof st, &n, timeout) != 0) return 0;
  return st.arm_state == GUARDIAN_ARMED;
}

int main(int argc, char **argv) {
  int chid = 1, hz = 250, use_ml = 0, load_threads = 0, do_arm = 1;
  double seconds = 20.0, delay_ms = 0.0, jitter_ms = 10.0, loss = 0.01;
  double dropout_at = -1.0, ml_fault_at = -1.0, ml_budget_us = 500.0, delay_start = 1.0;
  unsigned long seed = 1;
  const char *csv_path = NULL;
  plant_params_t P = {0.14, 0.9, 225.0, 0.45, 10.0, 0.024, 0.0}; /* centre of training ranges */

  for (int i = 1; i < argc; ++i) {
    const char *a = argv[i];
    const char *v = i + 1 < argc ? argv[i + 1] : NULL;
#define ARGD(name, var) else if (strcmp(a, name) == 0 && v) { var = atof(v); ++i; }
#define ARGI(name, var) else if (strcmp(a, name) == 0 && v) { var = atoi(v); ++i; }
    if (strcmp(a, "--mode") == 0 && v) {
      use_ml = strcmp(v, "ml") == 0;
      if (!use_ml && strcmp(v, "pid") != 0) { fprintf(stderr, "--mode pid|ml\n"); return 2; }
      ++i;
    }
    ARGI("--hz", hz) ARGI("--chid", chid) ARGI("--load-threads", load_threads)
    ARGD("--seconds", seconds) ARGD("--delay-ms", delay_ms) ARGD("--jitter-ms", jitter_ms)
    ARGD("--loss", loss) ARGD("--delay-start", delay_start) ARGD("--dropout-at", dropout_at) ARGD("--ml-fault-at", ml_fault_at)
    ARGD("--ml-budget-us", ml_budget_us) ARGD("--wall", P.wall) ARGD("--stiffness", P.stiffness)
    ARGD("--mass", P.mass) ARGD("--tau", P.tau) ARGD("--gain", P.gain) ARGD("--disturbance", P.disturbance)
    else if (strcmp(a, "--seed") == 0 && v) { seed = strtoul(v, NULL, 10); ++i; }
    else if (strcmp(a, "--csv") == 0 && v) { csv_path = v; ++i; }
    else if (strcmp(a, "--no-arm") == 0) { do_arm = 0; }
    else { fprintf(stderr, "unknown argument %s (see header comment)\n", a); return 2; }
#undef ARGD
#undef ARGI
  }
  if (hz < 50 || hz > 1000 || seconds <= 0) { fprintf(stderr, "bad --hz/--seconds\n"); return 2; }
  rng_state ^= (uint64_t)seed * 0x9E3779B97F4A7C15ull;
  if (!rng_state) rng_state = 1;

  const int64_t period_ns = 1000000000LL / hz;
  const double dt = 1.0 / hz;
  const long ticks = (long)(seconds * hz);

  guardian_connection_t *conn = NULL;
  if (guardian_connect(chid, &conn) != 0) {
    perror("guardian_connect");
    fprintf(stderr, "[mlsim] is guardian_supervisor running?\n");
    return 1;
  }

  pthread_t loaders[16];
  if (load_threads > 16) load_threads = 16;
  for (int i = 0; i < load_threads; ++i) pthread_create(&loaders[i], NULL, load_thread, NULL);

  FILE *csv = csv_path ? fopen(csv_path, "w") : NULL;
  if (csv) fprintf(csv, "t,target_operator,target_received,age_ms,x,v,u_pid,delta,u_proposed,applied,authority,arm,fault,ml_status,infer_ns,contact_force\n");

  int64_t *infer_ns = calloc((size_t)ticks, sizeof(int64_t));
  if (!infer_ns) return 1;

  guardian_pid_t pid;
  guardian_pid_init_exported(&pid);
  guardian_ml_set_enabled(use_ml);
  plant_state_t S = {0.15, 0.0, 0.0};
  packet_t q[MAX_PKTS];
  int nq = 0;
  int have_pkt = 0;
  packet_t latest = {0, 0, 0.15f};
  float op_target = 0.15f;
  int64_t next_step_ns = 0, next_pkt_ns = 0;

  const uint32_t session = (uint32_t)((guardian_now_ns() / 1000000LL) & 0x7fffffffLL) | 1u;
  uint32_t seq = 0;
  float prev_applied = 0.0f;
  long misses = 0, fallbacks = 0, ml_bad = 0, ml_over_budget = 0, disarmed_ticks = 0, n_infer = 0;
  int64_t max_late = 0;
  double sq_err = 0.0;
  int armed = 0;
  const int64_t start = guardian_now_ns();
  int64_t deadline = start + period_ns;
  next_step_ns = start;
  next_pkt_ns = start - 1000000000LL; /* link already up for 1 s, target held */

  for (long tick = 0; tick < ticks; ++tick) {
    const int64_t now = guardian_now_ns();
    const double t = (double)(now - start) / 1e9;

    /* --- operator + simulated network (generation stamped on our monotonic clock) --- */
    if (now >= next_step_ns) { /* piecewise-constant operator target, 0.4-1.0 s holds */
      op_target = (float)(0.05 + urand() * (P.wall + 0.08 - 0.05));
      next_step_ns = now + (int64_t)((0.4 + 0.6 * urand()) * 1e9);
    }
    while (next_pkt_ns <= now) {
      const int lost = urand() < loss || (dropout_at >= 0 && (double)(next_pkt_ns - start) / 1e9 >= dropout_at);
      if (!lost && nq < MAX_PKTS) {
        q[nq].gen_ns = next_pkt_ns;
        /* Arm on a healthy link first; the delay impairment starts at --delay-start
         * (the v1 supervisor refuses re-arm with information age > 80 ms). */
        const double d = (double)(next_pkt_ns - start) / 1e9 >= delay_start ? delay_ms : 0.0;
        q[nq].arrive_ns = next_pkt_ns + (int64_t)((d + urand() * jitter_ms) * 1e6);
        q[nq].target = next_pkt_ns < start ? 0.15f : op_target;
        nq++;
      }
      next_pkt_ns += PKT_PERIOD_NS;
    }
    for (int i = 0; i < nq;) {
      if (q[i].arrive_ns <= now) {
        if (!have_pkt || q[i].gen_ns > latest.gen_ns) latest = q[i];
        have_pkt = 1;
        q[i] = q[--nq];
      } else {
        ++i;
      }
    }
    if (do_arm && !armed && tick == 0 && have_pkt) {
      armed = send_rearm(conn, session, seq, now, latest.gen_ns, period_ns);
      fprintf(stderr, "[mlsim] explicit re-arm at start: %s\n", armed ? "ARMED" : "refused");
    }

    /* --- controller --- */
    const float age_s = have_pkt ? (float)((double)(now - latest.gen_ns) / 1e9) : 1e3f;
    const float r = latest.target;
    const float u_pid = guardian_pid_step(&pid, r, (float)S.x, (float)S.v, (float)dt);
    float feats[GUARDIAN_ML_N_FEATURES] = {(float)S.x, (float)S.v, r, r - (float)S.x, prev_applied, age_s, u_pid};
    if (ml_fault_at >= 0 && t >= ml_fault_at) feats[GUARDIAN_ML_F_X] = NAN; /* injected invalid inference input */
    float delta = 0.0f;
    const int64_t t0 = guardian_now_ns();
    guardian_ml_status_t ms = guardian_ml_residual(feats, &delta);
    const int64_t el = guardian_now_ns() - t0;
    if (use_ml) {
      infer_ns[n_infer++] = el;
      if (ms != GUARDIAN_ML_OK) { ml_bad++; fallbacks++; delta = 0.0f; }
      else if ((double)el > ml_budget_us * 1000.0) { ml_over_budget++; fallbacks++; delta = 0.0f; }
    }
    const float u = u_pid + delta;

    /* --- supervisor decides (unchanged v1 policy, separate process) --- */
    guardian_command_msg_t cmd;
    memset(&cmd, 0, sizeof cmd);
    cmd.hdr.version = GUARDIAN_PROTOCOL_VERSION;
    cmd.hdr.type = GUARDIAN_MSG_COMMAND;
    cmd.hdr.session_id = session;
    cmd.hdr.sequence = ++seq;
    cmd.generated_at_ns = now;
    cmd.echo_generated_at_ns = have_pkt ? latest.gen_ns : now;
    cmd.requested_duty = u;
    cmd.has_fresh_packet = (uint8_t)have_pkt;
    cmd.controller_alive = 1;
    guardian_status_msg_t st;
    size_t n = 0;
    float applied = 0.0f, authority = 0.0f;
    uint32_t arm = GUARDIAN_DISARMED, fault = GUARDIAN_FAULT_SUPERVISOR_HOLD;
    if (guardian_send(conn, &cmd, sizeof cmd, &st, sizeof st, &n, period_ns) == 0) {
      applied = st.applied_duty;
      authority = st.authority;
      arm = st.arm_state;
      fault = st.fault;
    } /* else: no reply -> plant gets zero duty (fail closed) */
    if (arm == GUARDIAN_DISARMED) disarmed_ticks++;

    double fc = 0.0;
    plant_step(&S, &P, applied, dt, &fc);
    prev_applied = applied;
    sq_err += (S.x - op_target) * (S.x - op_target);

    if (csv && tick % 5 == 0)
      fprintf(csv, "%.4f,%.4f,%.4f,%.2f,%.5f,%.5f,%.5f,%.5f,%.5f,%.5f,%.3f,%u,%u,%d,%lld,%.4f\n", t, op_target, r,
              age_s * 1000.0, S.x, S.v, u_pid, delta, u, applied, authority, arm, fault, (int)ms, (long long)el, fc);

    const int64_t late = guardian_sleep_until_ns(deadline);
    if (late > max_late) max_late = late;
    if (late > period_ns) misses++;
    deadline += period_ns;
    if (late > period_ns) deadline = guardian_now_ns() + period_ns; /* re-phase after overrun */
  }

  load_run = 0;
  for (int i = 0; i < load_threads; ++i) pthread_join(loaders[i], NULL);
  if (csv) fclose(csv);

  int64_t med = 0, p99 = 0, mx = 0;
  if (n_infer > 0) {
    qsort(infer_ns, (size_t)n_infer, sizeof(int64_t), cmp_i64);
    med = infer_ns[n_infer / 2];
    p99 = infer_ns[(long)((double)(n_infer - 1) * 0.99)];
    mx = infer_ns[n_infer - 1];
  }
  printf("SUMMARY {\"mode\":\"%s\",\"model_id\":\"%s\",\"hz\":%d,\"ticks\":%ld,\"delay_ms\":%.1f,\"jitter_ms\":%.1f,"
         "\"loss\":%.3f,\"dropout_at\":%.2f,\"load_threads\":%d,\"infer_ns_median\":%lld,\"infer_ns_p99\":%lld,"
         "\"infer_ns_max\":%lld,\"inferences\":%ld,\"ml_invalid\":%ld,\"ml_over_budget\":%ld,\"fallbacks\":%ld,"
         "\"deadline_misses\":%ld,\"max_wake_late_us\":%.1f,\"disarmed_frac\":%.4f,\"rms_vs_operator_target\":%.5f,"
         "\"plant\":\"simulated\"}\n",
         use_ml ? "ml" : "pid", guardian_ml_model_id(), hz, ticks, delay_ms, jitter_ms, loss, dropout_at, load_threads,
         (long long)med, (long long)p99, (long long)mx, n_infer, ml_bad, ml_over_budget, fallbacks, misses,
         (double)max_late / 1000.0, (double)disarmed_ticks / (double)ticks, sqrt(sq_err / (double)ticks));
  free(infer_ns);
  guardian_disconnect(conn);
  return 0;
}
