import { execFileSync } from 'node:child_process';
import { RUN, account, check, failures, issue, psql, userId } from './proof-lib.mjs';

const bindings = [
  ['request', 'Identity.Application.Messages:SendSignInCode'],
  ['delivery', 'Mailer.Contracts:AccountNoticeEmail'],
];
const rabbit = (...args) => execFileSync('docker',
  ['exec', 'fr-tech-local-rabbitmq-1', 'rabbitmqadmin', ...args],
  { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });

const email = await account('r2-transport');
const id = userId(email);
if (!id) throw new Error('The local fixture account was not created.');
const queues = [];
try {
  for (const [part, exchange] of bindings) {
    const queue = `email-code-round2-proof-${RUN}-${part}`;
    rabbit('declare', 'queue', '--name', queue, '--durable', 'true');
    queues.push(queue);
    rabbit('declare', 'binding', '--source', exchange, '--destination-type', 'queue', '--destination', queue, '--routing-key', '#');
  }
  const { r, mail, code } = await issue(email, id);
  if (r.status !== 204) throw new Error(`The fixture request returned HTTP ${r.status}.`);
  if (!mail) throw new Error('The fixture mail did not arrive.');
  if (!code) throw new Error('The fixture mail arrived without a readable code.');
  const messages = queues.map((queue) =>
    rabbit('get', 'messages', '-q', queue, '-c', '5', '-a', 'ack_requeue_true', '--table-style', 'borderless'));
  // Only print the outcome. The temporary queues are read on a quiet local stack.
  const captured = messages.every((output) => output.includes(email));
  const codeText = new RegExp(`(?<![0-9a-f])${code}(?![0-9a-f])`, 'i');
  check('RabbitMQ request and delivery envelope both captured for the fixture', captured);
  check('Fixture RabbitMQ messages contain neither a code field nor the delivered code',
    captured && messages.every((output) => !/"(?:signInCode|code)"\s*:/i.test(output.replaceAll('\\"', '"')) && !codeText.test(output)));

  const rows = psql(`select json_build_object('request',to_jsonb(r),'codeMetadata',to_jsonb(c)-'CodeHash'-'KeyProtected')
    from "SignInCodeRequests" r join "SignInCodes" c on c."RequestId"=r."Id" where r."UserId"='${id}'`);
  check('PostgreSQL request and code metadata have no plaintext code', !!rows && !codeText.test(rows));
} finally {
  for (const queue of queues) rabbit('delete', 'queue', '--name', queue);
  psql(`delete from "SignInCodeRequests" where "Email"='${email}'`);
}

process.exitCode = failures > 0 ? 1 : 0;
