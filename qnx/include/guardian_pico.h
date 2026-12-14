#ifndef GUARDIAN_PICO_H
#define GUARDIAN_PICO_H

#include <stddef.h>
#include <stdint.h>

typedef struct {
  int fd;
  int motor;
  int armed;
  int duty;
  int ready;
  int64_t sample_at_ns;
  float position;
  size_t length;
  int discard;
  char line[128];
} guardian_pico_t;

int guardian_pico_open(guardian_pico_t *pico, const char *device, int motor);
int guardian_pico_command(guardian_pico_t *pico, const char *kind, uint32_t session, uint32_t seq, int duty);
float guardian_pico_position(guardian_pico_t *pico, int64_t now_ns);

#endif
