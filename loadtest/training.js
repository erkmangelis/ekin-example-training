// k6 load test for the training API: https://grafana.com/docs/k6/latest/
//   k6 run loadtest/training.js
//   docker run --rm -i --network host grafana/k6:2.4.0 run - < loadtest/training.js
// Settings come from environment variables (k6 run -e NAME=value, or docker run -e NAME=value):
//   BASE_URL   the API, http://localhost:8080 by default
//   VUS        concurrent virtual users, 20 by default
//   DURATION   how long to keep the load up, 30s by default
//   TOKEN      a bearer access token of a member of COMPANY
//   COMPANY    the company's id (X-Organization-Id); it needs a published course with a reading.
//              Without both, only the health check is measured.
// Turn rate limiting off for the API under test (RATE_LIMITING_ENABLED=false in compose), or the
// limit, not the API, is what gets measured. See docs/load-testing.md.
import http from 'k6/http';
import { check, group } from 'k6';

const baseUrl = __ENV.BASE_URL || 'http://localhost:8080';
const auth = __ENV.TOKEN && __ENV.COMPANY
  ? { Authorization: `Bearer ${__ENV.TOKEN}`, 'X-Organization-Id': __ENV.COMPANY }
  : null;
const headers = { 'Content-Type': 'application/json', ...(auth || {}) };

export const options = {
  scenarios: {
    training: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 20),
      duration: __ENV.DURATION || '30s',
    },
  },
  // The run fails when these are not met, so CI fails on a regression.
  thresholds: {
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<500'],
    checks: ['rate>0.99'],
  },
};

export function setup() {
  const ready = http.get(`${baseUrl}/health/ready`);
  if (ready.status !== 200) {
    throw new Error(`${baseUrl}/health/ready answered ${ready.status}; start the API first.`);
  }
  if (!auth) {
    console.warn('No TOKEN and COMPANY: measuring the health check only.');
    return {};
  }
  // A published course with a reading, which every iteration takes and marks done.
  for (const card of http.get(`${baseUrl}/v1/courses`, { headers }).json()) {
    if (card.status !== 'Published') continue;
    const course = http.get(`${baseUrl}/v1/courses/${card.id}`, { headers }).json();
    const reading = course.lessons.find((lesson) => lesson.kind === 'Reading');
    if (reading) return { course: course.id, lesson: reading.id };
  }
  throw new Error('The company has no published course with a reading.');
}

export default function (data) {
  if (!auth) {
    check(http.get(`${baseUrl}/health/ready`), { 'ready answers 200': (r) => r.status === 200 });
    return;
  }

  group('browse, take a course and mark a reading done', () => {
    const list = http.get(`${baseUrl}/v1/courses`, { headers, tags: { name: 'GET /v1/courses' } });
    check(list, { 'catalogue answers 200': (r) => r.status === 200 });

    const course = http.get(`${baseUrl}/v1/courses/${data.course}`, { headers, tags: { name: 'GET /v1/courses/{id}' } });
    check(course, { 'course answers 200': (r) => r.status === 200 });

    const done = http.post(`${baseUrl}/v1/courses/${data.course}/lessons/${data.lesson}/complete`, '{}', { headers, tags: { name: 'POST …/complete' } });
    check(done, { 'complete answers 200': (r) => r.status === 200 });
  });
}
