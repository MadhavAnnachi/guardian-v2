#include "guardian_pico.h"

#include <fcntl.h>
#include <math.h>
#include <stdint.h>
#include <stdio.h>
#include <termios.h>
#include <unistd.h>

int guardian_pico_open(guardian_pico_t *pico, const char *device, int motor) {
  pico->motor = motor;
  pico->fd = open(device, (motor ? O_RDWR : O_RDONLY) | O_NOCTTY | O_NONBLOCK);
  if (pico->fd < 0) return -1;
  struct termios tty;
  if (tcgetattr(pico->fd, &tty) == 0) {
    tty.c_iflag = 0;
    tty.c_lflag = 0;
    if (motor) {
      tty.c_cflag |= CLOCAL;
#ifdef __QNXNTO__
      tty.c_cflag &= ~(tcflag_t)3; /* QNX IHFLOW and OHFLOW. */
#endif
    }
    tty.c_cc[VMIN] = 0;
    tty.c_cc[VTIME] = 0;
    if (tcsetattr(pico->fd, TCSANOW, &tty) == 0 &&
        tcflush(pico->fd, TCIFLUSH) == 0) return 0;
  }
  close(pico->fd);
  pico->fd = -1;
  return -1;
}

int guardian_pico_command(guardian_pico_t *pico, const char *kind, uint32_t session, uint32_t seq, int duty) {
  char line[80];
  int count = snprintf(line, sizeof(line), "\n%s %u %u %d\n", kind, session, seq, duty);
  return count > 0 && count < (int)sizeof(line) &&
         write(pico->fd, line, (size_t)count) == count;
}

float guardian_pico_position(guardian_pico_t *pico, int64_t now_ns) {
  /* One bounded nonblocking read per RT tick. Ignore partial and overlong lines. */
  char bytes[256];
  const ssize_t count = read(pico->fd, bytes, sizeof(bytes));
  for (ssize_t i = 0; i < count; ++i) {
    const char c = bytes[i];
    if (c == '\r') continue;
    if (c == '\n') {
      unsigned raw;
      float position;
      int end = 0;
      int armed = 0;
      int duty = 0;
      int ready = 0;
      pico->line[pico->length] = '\0';
      int parsed = 0;
      if (!pico->discard) {
        if (pico->motor) {
          parsed = sscanf(pico->line, "MOTOR %5u %16f %1d %4d %1d%n",
                          &raw, &position, &armed, &duty, &ready, &end) == 5 &&
                   (ready == 0 || ready == 1) && (armed == 0 || armed == 1) && duty >= -300 && duty <= 300 &&
                   (armed || duty == 0);
        } else {
          parsed = sscanf(pico->line, "STAT 0 0 %5u %16f 0 0 LATCHED%n",
                          &raw, &position, &end) == 2;
        }
      }
      if (parsed && end > 0 && pico->line[end] == '\0' && raw <= UINT16_MAX &&
          isfinite(position) && position >= -1.0f && position <= 1.0f) {
        pico->ready = ready;
        pico->armed = armed;
        pico->duty = duty;
        pico->sample_at_ns = now_ns;
        pico->position = (position + 1.0f) / 2.0f;
      }
      pico->discard = 0;
      pico->length = 0;
    } else if (c == '\0' || pico->length == sizeof(pico->line) - 1) {
      pico->discard = 1;
    } else if (!pico->discard) {
      pico->line[pico->length++] = c;
    }
  }
  return pico->sample_at_ns > 0 && now_ns - pico->sample_at_ns <= (pico->motor ? 80000000LL : 250000000LL)
             ? pico->position : NAN;
}
