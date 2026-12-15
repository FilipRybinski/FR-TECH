// Runs INSIDE a throw-away container on the compose network (see security_round_proof.mjs): it calls Identity
// directly (no Gateway rate limit) and prints the response times, in milliseconds, as JSON.
// Input (environment): TARGET, KNOWN_CONFIRMED, KNOWN_UNCONFIRMED (addresses of throw-away accounts), SAMPLES.
const target = process.env.TARGET;
const samples = Number(process.env.SAMPLES ?? 200);
const rnd = () => `nobody-${Math.random().toString(36).slice(2)}@example.test`;
const endpoints = {
  'SignIn/Code/Request': { path: '/Identity/SignIn/Code/Request', known: process.env.KNOWN_CONFIRMED },
  ForgotPassword: { path: '/Identity/ForgotPassword', known: process.env.KNOWN_CONFIRMED },
  ResendConfirmationEmail: { path: '/Identity/ResendConfirmationEmail', known: process.env.KNOWN_UNCONFIRMED },
};
async function once(path, email) {
  const start = process.hrtime.bigint();
  const response = await fetch(target + path, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email }),
  });
  await response.arrayBuffer();
  return { ms: Number(process.hrtime.bigint() - start) / 1e6, status: response.status };
}
const result = {};
for (const [name, { path, known }] of Object.entries(endpoints)) {
  for (let i = 0; i < 30; i++) await once(path, i % 2 ? known : rnd()); // warm-up
  const knownMs = [];
  const unknownMs = [];
  const statuses = new Set();
  for (let i = 0; i < samples; i++) {
    // alternate, and swap the order each round, so drift does not favour one arm
    const order = i % 2 ? ['known', 'unknown'] : ['unknown', 'known'];
    for (const arm of order) {
      const r = await once(path, arm === 'known' ? known : rnd());
      statuses.add(r.status);
      (arm === 'known' ? knownMs : unknownMs).push(r.ms);
    }
  }
  result[name] = { knownMs, unknownMs, statuses: [...statuses] };
}
console.log(JSON.stringify(result));
