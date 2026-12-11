#ifndef GUARDIAN_ML_H
#define GUARDIAN_ML_H

/*
 * Guardian v2 learned residual controller (native inference, no runtime deps).
 *
 *   u_proposed = u_PID + delta_ML,   |delta_ML| <= GUARDIAN_ML_RESIDUAL_MAX
 *
 * The residual is a performance component, not a safety component: callers
 * submit u_proposed to the unchanged v1 supervisor, which keeps final
 * authority. Any failure returns a non-zero code and *delta = 0 (discard).
 * Static weights and buffers only: no allocation, filesystem or network.
 */

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define GUARDIAN_ML_N_FEATURES 7
/* Feature order (must match ml/controller.py FEATURES). */
enum {
  GUARDIAN_ML_F_X = 0,          /* local position */
  GUARDIAN_ML_F_V = 1,          /* local velocity */
  GUARDIAN_ML_F_TARGET = 2,     /* latest received operator target */
  GUARDIAN_ML_F_ERR = 3,        /* target - x */
  GUARDIAN_ML_F_PREV_APPLIED = 4, /* supervisor-applied duty, previous tick */
  GUARDIAN_ML_F_AGE_S = 5,      /* information age of the target (s) */
  GUARDIAN_ML_F_U_PID = 6       /* PID proposal this tick */
};

typedef enum guardian_ml_status {
  GUARDIAN_ML_OK = 0,
  GUARDIAN_ML_DISABLED = 1,
  GUARDIAN_ML_BAD_INPUT = 2,
  GUARDIAN_ML_BAD_OUTPUT = 3
} guardian_ml_status_t;

/* Compute the bounded residual. On any status other than OK, *delta == 0. */
guardian_ml_status_t guardian_ml_residual(
    const float features[GUARDIAN_ML_N_FEATURES], float *delta);

void guardian_ml_set_enabled(int enabled);
int guardian_ml_enabled(void);
float guardian_ml_residual_max(void);
const char *guardian_ml_model_id(void);

/* Baseline PID exported with the model (gains tuned in ml/train.py). */
typedef struct guardian_pid {
  float kp, ki, kd, integ_limit;
  float integ;
} guardian_pid_t;

void guardian_pid_init_exported(guardian_pid_t *pid);
/* u = kp*e + ki*integ - kd*v, integ clamped (anti-windup). */
float guardian_pid_step(guardian_pid_t *pid, float target, float x, float v, float dt);

#ifdef __cplusplus
}
#endif

#endif /* GUARDIAN_ML_H */
