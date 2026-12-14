#include "guardian_trajectory.h"
#include <assert.h>
#include <math.h>
#include <stdio.h>

int main(void) {
  guardian_trajectory_t trajectory = {0};
  const double dt = 0.01;
  float duty = guardian_trajectory_step(&trajectory, 0.25, 0.6, -0.255f, dt);
  assert(duty == 0 && trajectory.velocity > 0 && trajectory.velocity <= 0.016);
  for (int i = 0; i < 60; ++i) {
    const double previous = trajectory.velocity;
    duty = guardian_trajectory_step(&trajectory, 0.25, 0.6, -0.255f, dt);
    assert(duty <= 0 && duty >= -0.255f);
    assert(fabs(trajectory.velocity - previous) <= 0.0160001);
    assert(trajectory.velocity <= 0.3200001);
  }
  assert(duty < 0);
  assert(guardian_trajectory_step(&trajectory, 0.25, 0.6, 0, dt) == 0);
  assert(!trajectory.active);
  assert(guardian_trajectory_step(&trajectory, 0.5, 0.6, -0.255f, dt) == 0);
  assert(trajectory.depth > 0.5 && trajectory.depth < 0.505);
  assert(guardian_trajectory_step(&trajectory, NAN, 0.6, -0.255f, dt) == 0);
  assert(!trajectory.active);
  assert(guardian_trajectory_step(&trajectory, 0.5, 0.6, -0.255f, 0.06) == 0);
  assert(!trajectory.active);

  guardian_trajectory_step(&trajectory, 0.34, 0.38, -0.255f, dt);
  for (int i = 0; i < 80; ++i) {
    guardian_trajectory_step(&trajectory, 0.34, 0.38, -0.255f, dt);
    assert(trajectory.velocity < 0.19 && trajectory.depth <= 0.38);
  }
  assert(fabs(trajectory.depth - 0.38) < 1e-6 && trajectory.velocity == 0);
  trajectory = (guardian_trajectory_t){0};
  for (int i = 0; i < 60; ++i) {
    guardian_trajectory_step_scaled(&trajectory, 0.2, 0.6, -0.255f, dt, 0.25);
    assert(trajectory.velocity <= 0.0800001);
  }
  assert(trajectory.velocity > 0 && trajectory.depth < 0.26);
  puts("ok: bounded trajectory, slower contact, immediate cancellation and fresh re-anchor");
  return 0;
}
