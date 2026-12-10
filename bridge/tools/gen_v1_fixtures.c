/* Emits golden GUQ1/GUR1 hex fixtures from the unchanged v1 header.
 * cc -std=c11 -I../qnx/include tools/gen_v1_fixtures.c -o /tmp/gen && /tmp/gen */
#include <stdio.h>
#include <string.h>
#include "guardian_udp.h"
#include "guardian_msg.h"

_Static_assert(sizeof(guardian_udp_request_t) == 52, "GUQ1 must be 52 bytes");
_Static_assert(sizeof(guardian_udp_response_t) == 40, "GUR1 must be 40 bytes");

static void hex(const char *name, const void *p, size_t n) {
  const unsigned char *b = p;
  printf("  \"%s\": \"", name);
  for (size_t i = 0; i < n; ++i) printf("%02x", b[i]);
  printf("\"");
}

int main(void) {
  guardian_udp_request_t q;
  memset(&q, 0, sizeof q);
  q.magic = GUARDIAN_UDP_REQUEST_MAGIC;
  q.session_id = 0x12345679u;
  q.sequence = 42;
  q.flags = GUARDIAN_UDP_FLAG_ANGLE_FROM_LAB;
  q.generated_at_ns = 123456789012345LL;
  q.requested_duty = -0.25f;
  q.applied_duty = -0.125f;
  q.authority = 0.75f;
  q.arm_state = GUARDIAN_FADING;
  q.fault = GUARDIAN_FAULT_STALE_INFO;
  q.info_age_ms = 128.5f;
  q.paddle_angle = 0.375f;

  guardian_udp_response_t r;
  memset(&r, 0, sizeof r);
  r.magic = GUARDIAN_UDP_RESPONSE_MAGIC;
  r.session_id = 0x12345679u;
  r.sequence = 42;
  r.rearm_token = 3;
  r.disarm_token = 7;
  r.echo_generated_at_ns = 123456789012345LL;
  r.contact_force = -1.5f;
  r.paddle_angle = 0.375f;
  r.wall_position = 0.35f;

  printf("{\n");
  hex("guq1", &q, sizeof q);
  printf(",\n");
  hex("gur1", &r, sizeof r);
  printf("\n}\n");
  return 0;
}
