/* JAX <-> C parity and fail-closed checks for guardian_ml. */
#include <math.h>
#include <stdio.h>
#include <string.h>

#include "guardian_ml.h"
#include "guardian_ml_golden.h"

#define TOL 2e-5f

static int fails = 0;
static void check(int ok, const char *what) {
  printf("%s: %s\n", ok ? "ok" : "FAIL", what);
  if (!ok) fails++;
}

int main(void) {
  check(guardian_ml_enabled() == 0, "residual is disabled by default (PID-only)");
  guardian_ml_set_enabled(1);
  check(strcmp(guardian_ml_model_id(), GUARDIAN_ML_GOLDEN_MODEL_ID) == 0, "golden fixtures match exported model id");
  float max_err = 0.0f;
  for (int n = 0; n < GUARDIAN_ML_GOLDEN_N; ++n) {
    float d = 99.0f;
    if (guardian_ml_residual(&guardian_ml_golden_in[n * GUARDIAN_ML_N_FEATURES], &d) != GUARDIAN_ML_OK) {
      check(0, "golden input accepted");
      continue;
    }
    const float e = fabsf(d - guardian_ml_golden_out[n]);
    if (e > max_err) max_err = e;
  }
  printf("max |C - JAX| over %d fixtures = %.3g (tol %.1g)\n", GUARDIAN_ML_GOLDEN_N, max_err, TOL);
  check(max_err <= TOL, "C inference matches JAX within tolerance");

  float f[GUARDIAN_ML_N_FEATURES] = {0};
  float d = 1.0f;
  f[GUARDIAN_ML_F_V] = NAN;
  check(guardian_ml_residual(f, &d) == GUARDIAN_ML_BAD_INPUT && d == 0.0f, "NaN input rejected, residual discarded");
  f[GUARDIAN_ML_F_V] = INFINITY;
  d = 1.0f;
  check(guardian_ml_residual(f, &d) == GUARDIAN_ML_BAD_INPUT && d == 0.0f, "Inf input rejected");

  f[GUARDIAN_ML_F_V] = 1e30f;
  d = 1.0f;
  guardian_ml_status_t st = guardian_ml_residual(f, &d);
  check(st == GUARDIAN_ML_OK && fabsf(d) <= guardian_ml_residual_max(), "extreme finite input stays bounded");

  guardian_ml_set_enabled(0);
  d = 1.0f;
  f[GUARDIAN_ML_F_V] = 0.0f;
  check(guardian_ml_residual(f, &d) == GUARDIAN_ML_DISABLED && d == 0.0f, "disabled model contributes zero");
  guardian_ml_set_enabled(1);

  guardian_pid_t pid;
  guardian_pid_init_exported(&pid);
  for (int i = 0; i < 100000; ++i) guardian_pid_step(&pid, 1.0f, 0.0f, 0.0f, 0.004f);
  check(fabsf(pid.integ) <= pid.integ_limit, "PID integrator anti-windup clamp");
  return fails ? 1 : 0;
}
