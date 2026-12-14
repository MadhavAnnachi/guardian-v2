#include "guardian_trajectory.h"

#include <math.h>

float guardian_trajectory_step_scaled(guardian_trajectory_t *s, double measured,
                                      double goal, float duty_bound, double dt, double authority) {
  if (!isfinite(measured) || measured < 0 || measured > 1 ||
      !isfinite(goal) || goal < 0 || goal > 1 ||
      !isfinite(duty_bound) || duty_bound == 0 || !(dt > 0 && dt <= 0.02) ||
      !(authority > 0 && authority <= 1)) {
    s->active = 0;
    s->velocity = 0;
    return 0;
  }
  if (!s->active) {
    s->depth = measured;
    s->velocity = 0;
    s->active = 1;
  }

  const double acceleration = 1.6;
  const double contact_blend = fmin(1, fabs(s->depth - 0.35) / 0.08);
  const double speed_limit = authority * (0.12 + 0.20 * contact_blend * contact_blend * (3 - 2 * contact_blend));
  const double error = goal - s->depth;
  const double max_change = acceleration * dt;
  const double brake_speed = sqrt(max_change * max_change + 2 * acceleration * fabs(error)) - max_change;
  const double desired = copysign(fmin(speed_limit, brake_speed), error);
  s->velocity += fmax(-max_change, fmin(max_change, desired - s->velocity));
  const double next = s->depth + s->velocity * dt;
  if ((error > 0 && next >= goal) || (error < 0 && next <= goal) || fabs(error) < 1e-6) {
    s->depth = goal;
    s->velocity = 0;
  } else {
    s->depth = fmax(0, fmin(1, next));
  }

  const double direction = duty_bound > 0 ? 1 : -1;
  const double lag = direction * (measured - s->depth);
  if (lag <= 0.004) return 0;
  const double approach = fmin(1, (lag - 0.004) / 0.025);
  const double duty = 0.225 + 0.030 * approach;
  return (float)copysign(fmin(duty, fabs(duty_bound)), duty_bound);
}

float guardian_trajectory_step(guardian_trajectory_t *s, double measured,
                               double goal, float duty_bound, double dt) {
  return guardian_trajectory_step_scaled(s, measured, goal, duty_bound, dt, 1.0);
}
