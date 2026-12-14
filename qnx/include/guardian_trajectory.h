#ifndef GUARDIAN_TRAJECTORY_H
#define GUARDIAN_TRAJECTORY_H

typedef struct {
  double depth;
  double velocity;
  int active;
} guardian_trajectory_t;

/* measured and goal are normalized depth. The signed duty bound uses Pico
 * polarity, where positive duty retracts the probe. Zero cancels the move. */
float guardian_trajectory_step_scaled(guardian_trajectory_t *trajectory, double measured,
                                      double goal, float duty_bound, double dt, double authority);
float guardian_trajectory_step(guardian_trajectory_t *trajectory, double measured,
                               double goal, float duty_bound, double dt);

#endif
