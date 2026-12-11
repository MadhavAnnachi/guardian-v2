#include "guardian_ml.h"

#include <math.h>

#include "guardian_ml_weights.h"

#if GUARDIAN_ML_N_IN != GUARDIAN_ML_N_FEATURES
#error "exported model feature count does not match guardian_ml.h"
#endif

static volatile int g_enabled = 0; /* PID-only by default: the residual showed no held-out gain (ml/results/eval.md). */

void guardian_ml_set_enabled(int enabled) { g_enabled = enabled ? 1 : 0; }
int guardian_ml_enabled(void) { return g_enabled; }
float guardian_ml_residual_max(void) { return GUARDIAN_ML_RESIDUAL_MAX; }
const char *guardian_ml_model_id(void) { return GUARDIAN_ML_MODEL_ID; }

guardian_ml_status_t guardian_ml_residual(
    const float features[GUARDIAN_ML_N_FEATURES], float *delta) {
  *delta = 0.0f;
  if (!g_enabled) return GUARDIAN_ML_DISABLED;

  float in[GUARDIAN_ML_N_IN];
  for (int i = 0; i < GUARDIAN_ML_N_IN; ++i) {
    if (!isfinite(features[i])) return GUARDIAN_ML_BAD_INPUT;
    in[i] = (features[i] - guardian_ml_norm_mean[i]) / guardian_ml_norm_std[i];
  }

  float h1[GUARDIAN_ML_H1];
  for (int j = 0; j < GUARDIAN_ML_H1; ++j) {
    float acc = guardian_ml_b0[j];
    for (int i = 0; i < GUARDIAN_ML_N_IN; ++i) acc += in[i] * guardian_ml_w0[i * GUARDIAN_ML_H1 + j];
    h1[j] = tanhf(acc);
  }
  float h2[GUARDIAN_ML_H2];
  for (int j = 0; j < GUARDIAN_ML_H2; ++j) {
    float acc = guardian_ml_b1[j];
    for (int i = 0; i < GUARDIAN_ML_H1; ++i) acc += h1[i] * guardian_ml_w1[i * GUARDIAN_ML_H2 + j];
    h2[j] = tanhf(acc);
  }
  float z = guardian_ml_b2[0];
  for (int i = 0; i < GUARDIAN_ML_H2; ++i) z += h2[i] * guardian_ml_w2[i];

  const float d = GUARDIAN_ML_RESIDUAL_MAX * tanhf(z);
  if (!isfinite(d) || fabsf(d) > GUARDIAN_ML_RESIDUAL_MAX) return GUARDIAN_ML_BAD_OUTPUT;
  *delta = d;
  return GUARDIAN_ML_OK;
}

void guardian_pid_init_exported(guardian_pid_t *pid) {
  pid->kp = GUARDIAN_PID_KP;
  pid->ki = GUARDIAN_PID_KI;
  pid->kd = GUARDIAN_PID_KD;
  pid->integ_limit = GUARDIAN_PID_INTEG_LIMIT;
  pid->integ = 0.0f;
}

float guardian_pid_step(guardian_pid_t *pid, float target, float x, float v, float dt) {
  const float e = target - x;
  float integ = pid->integ + e * dt;
  if (integ > pid->integ_limit) integ = pid->integ_limit;
  if (integ < -pid->integ_limit) integ = -pid->integ_limit;
  pid->integ = integ;
  return pid->kp * e + pid->ki * integ - pid->kd * v;
}
