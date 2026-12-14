/* Repeatable software-in-the-loop comparison. The plant is simulated. */
#include "guardian_policy.h"
#include "guardian_trajectory.h"

#include <math.h>
#include <stdio.h>
#include <stdlib.h>

typedef struct {
  double rmse;
  double within_band;
  double authority;
  double stale_drive_ms;
  double p95_error;
  double overshoot;
  double peak_contact_speed;
  double peak_depth;
} result_t;

static double target_at(double time) {
  const double rise = fmax(0, fmin(1, (time - 0.5) / 1.4));
  const double fall = fmax(0, fmin(1, (time - 3.0) / 1.4));
  return 0.28 + 0.13 * (rise * rise * (3 - 2 * rise) - fall * fall * (3 - 2 * fall));
}

static int compare_error(const void *a, const void *b) {
  const double x = *(const double *)a, y = *(const double *)b;
  return (x > y) - (x < y);
}

static result_t simulate(int injected_ms, int correction, FILE *trace) {
  const guardian_config_t config = guardian_default_config();
  guardian_supervisor_state_t supervisor;
  guardian_supervisor_reset(&supervisor);
  guardian_try_rearm(&supervisor, 0, 1, 0, &config);
  guardian_trajectory_t trajectory = {0};
  const double dt = 0.01;
  /* The live wired bench contributes approximately one 100 Hz tick. */
  const double delay = (injected_ms + 10) / 1000.0;
  double measured = 0.28, velocity = 0, squared_error = 0, authority_sum = 0;
  double peak_depth = measured, peak_contact_speed = 0;
  enum { samples = 550 };
  double errors[samples];
  int within = 0, stale_drive = 0;
  for (int i = 0; i < samples; ++i) {
    const double time = i * dt;
    const double reference = target_at(time);
    const double goal = target_at(time - delay);
    const double error = goal - measured;
    const double age = correction ? delay : 0;
    const double authority = guardian_authority_from_age(age, config.t_fade_s, config.t_off_s);
    const float bound = fabs(error) > 0.012 ? (float)copysign(0.255, -error) : 0;
    const float requested = guardian_trajectory_step_scaled(&trajectory, measured, goal, bound, dt, authority);
    const int64_t now_ns = 1000000000LL + i * 10000000LL;
    guardian_command_msg_t command = {0};
    command.hdr.session_id = 1;
    command.hdr.sequence = (uint32_t)i + 1;
    command.has_fresh_packet = 1;
    command.controller_alive = 1;
    command.echo_generated_at_ns = now_ns - (int64_t)(age * 1e9);
    command.requested_duty = requested;
    command.trajectory_speed_scaled = 1;
    const guardian_status_msg_t status = guardian_supervise(&supervisor, &command, now_ns, &config, 0);
    const double pwm = status.arm_state != GUARDIAN_DISARMED && requested * status.applied_duty > 0
                           ? status.applied_duty : 0;
    if (delay >= config.t_off_s && pwm != 0) stale_drive++;

    // First-order position plant with a breakaway threshold. Model parameters
    // are illustrative and have not been fitted to the physical paddle.
    const double speed = fabs(pwm) >= 0.215 ? -copysign(0.16 + 3 * (fabs(pwm) - 0.215), pwm) : 0;
    velocity += (speed - velocity) * 0.2;
    measured = fmax(0, fmin(1, measured + velocity * dt));
    const double tracking_error = reference - measured;
    errors[i] = fabs(tracking_error);
    peak_depth = fmax(peak_depth, measured);
    if (fabs(measured - 0.35) <= 0.025) peak_contact_speed = fmax(peak_contact_speed, fabs(velocity));
    if (trace) {
      fprintf(trace, "%d,%s,%.2f,%.6f,%.6f,%.6f,%.6f,%.6f,%u\n",
              injected_ms, correction ? "on" : "off", time, reference, goal, measured,
              status.authority, pwm, status.arm_state);
    }
    squared_error += tracking_error * tracking_error;
    within += fabs(tracking_error) <= 0.03;
    authority_sum += status.authority;
  }
  qsort(errors, samples, sizeof(errors[0]), compare_error);
  return (result_t){sqrt(squared_error / samples), 100.0 * within / samples,
                    100.0 * authority_sum / samples, stale_drive * dt * 1000,
                    errors[(samples * 95 + 99) / 100 - 1], fmax(0, peak_depth - 0.41),
                    peak_contact_speed, peak_depth};
}

int main(int argc, char **argv) {
  FILE *trace = argc > 1 ? fopen(argv[1], "w") : NULL;
  if (argc > 1 && !trace) {
    perror(argv[1]);
    return 1;
  }
  if (trace) {
    fputs("injected_ms,age_correction,time_s,reference_depth,received_depth,measured_depth,authority,pwm,arm_state\n", trace);
  }
  const int delays[] = {0, 20, 50, 70, 90, 100, 120, 200, 300};
  const result_t baseline = simulate(0, 1, NULL);
  puts("injected_ms,nominal_age_ms,age_correction,rmse_travel_pct,p95_error_travel_pct,within_3pct_travel_pct,nominal_index,peak_depth,overshoot_travel_pct,peak_contact_speed_travel_pct_s,mean_authority_pct,drive_past_cutoff_ms");
  for (size_t i = 0; i < sizeof(delays) / sizeof(delays[0]); ++i) {
    for (int correction = 1; correction >= (i == 0); --correction) {
      const result_t r = simulate(delays[i], correction, trace);
      printf("%d,%d,%s,%.2f,%.2f,%.2f,%.2f,%.4f,%.2f,%.2f,%.2f,%.0f\n",
             delays[i], delays[i] + 10, correction ? "on" : "off",
             r.rmse * 100, r.p95_error * 100, r.within_band, 100 * baseline.rmse / r.rmse,
             r.peak_depth, r.overshoot * 100, r.peak_contact_speed * 100, r.authority, r.stale_drive_ms);
    }
  }
  if (trace) fclose(trace);
  return 0;
}
