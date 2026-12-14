#!/usr/bin/env python3
"""
Repeatable permission proof for the notification inbox and the per-account
delete / undo endpoints. It talks to the LOCAL stack through the Gateway
(http://localhost:5080) and to the two local databases through `docker exec`.

What it proves (each line prints PASS/FAIL with the evidence):
  * guest: 401 on every endpoint;
  * inbox of account A and B (all / unread): public items for both, a personal
    message only for its recipient (also when it has no sender), withdrawn,
    expired and deleted-by-the-user items skipped;
  * mark read / delete / restore of a foreign and of a non-existent id: the
    SAME 404 answer and no state change in the database (both accounts);
  * bulk delete / restore: the answer lists only the ids really changed for the
    caller (foreign, missing and already-done ids are left out), at most 500 ids
    per call (400 above for restore, the newest 500 for "delete all");
  * eight parallel deletes or restores of one message send exactly ONE
    state-change event each (counted on the real SSE stream);
  * reading or deleting a shared announcement changes only the caller's state;
  * 400 for a bad status and a bad cursor; paging with equal timestamps;
  * delete / undo are idempotent, never touch the row itself (admin "Wysłane"),
    and keep the bell counter and the inbox unread list in step.

It creates two throw-away accounts and test rows, and removes them at the end.
Run: python notification_permission_proof.py | tee result.txt
Needs: the local stack (deploy/local), python 3, docker.  No secrets in the
file: the password of the throw-away accounts is random, made at run time.

The first lines record WHAT was tested: the commit, whether the working tree
equals that commit for the notification paths (tracked changes AND untracked
files are counted), and the IDs of the Docker images that served the run.
"""
import atexit
import base64
from datetime import datetime, timezone
import hashlib
import http.client
import json
import os
import secrets
import subprocess
import sys
import threading
import time
import uuid

# Random per run, never stored: throw-away local accounts only. The fixed prefix
# keeps the Identity password rules (upper, lower, digit, symbol) satisfied.
PW = 'Aa1-' + secrets.token_urlsafe(18)
UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) permission-proof'
RUN = secrets.token_hex(3)
TAG = f'PROOF{RUN}'
ENV = {**os.environ, 'MSYS_NO_PATHCONV': '1'}


def psql(db, sql):
    r = subprocess.run(['docker', 'exec', '-i', 'fr-tech-local-postgres-1', 'psql', '-U', 'postgres', '-d', db, '-tA', '-c', sql],
                       capture_output=True, text=True, encoding='utf-8', errors='replace', env=ENV)
    if r.returncode:
        print(r.stderr, file=sys.stderr)
    return r.stdout.strip()


ident = lambda sql: psql('FrTechIdentity', sql)
notif = lambda sql: psql('FrTechNotification', sql)


def call(method, path, body=None, jar=None, browser=None):
    c = http.client.HTTPConnection('localhost', 5080, timeout=60)
    headers = {'User-Agent': UA}
    cookies = dict(jar or {})
    if browser:
        cookies['browser_id'] = browser
    if cookies:
        headers['Cookie'] = '; '.join(f'{k}={v}' for k, v in cookies.items())
    data = None
    if body is not None:
        data = json.dumps(body)
        headers['Content-Type'] = 'application/json'
    c.request(method, path, data, headers)
    r = c.getresponse()
    raw = r.read().decode()
    hd = {k.lower(): v for k, v in r.getheaders()}
    if jar is not None:
        for k, v in r.getheaders():
            if k.lower() == 'set-cookie':
                name, _, val = v.split(';')[0].partition('=')
                if 'expires=thu, 01 jan 1970' in v.lower():
                    jar.pop(name, None)
                else:
                    jar[name] = val
    return r.status, raw, hd


def browser_id():
    return base64.urlsafe_b64encode(secrets.token_bytes(32)).decode().rstrip('=')


def signup(label):
    email = f'proof-{label}-{RUN}@example.test'
    st, raw, _ = call('POST', '/Identity/SignUp', {'email': email, 'name': 'Ala', 'surname': 'Test', 'password': PW,
                                                    'acceptTerms': True, 'language': 'pl'})
    assert st in (200, 201, 204), (st, raw[:200])
    ident(f"update \"Identities\" set \"EmailConfirmedAt\"=now() where \"Email\"='{email}'")
    return email


def signin(email, jar):
    end = time.time() + 120
    while True:  # the Gateway rate-limits sign-ins per IP
        r = call('POST', '/Identity/SignIn', {'email': email, 'password': PW}, jar, browser_id())
        if r[0] != 429 or time.time() > end:
            return r
        time.sleep(5)


results = []


def check(name, ok, detail=''):
    results.append(bool(ok))
    print(('PASS ' if ok else 'FAIL ') + name + (f' :: {detail}' if detail != '' else ''), flush=True)


def git(*args):
    root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
    return subprocess.run(['git', '-C', root, *args], capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.strip()


PATHS = ['microservices/Notification', 'microservices/Gateway', 'microservices-tests/MyApp.Notification.Tests.Unit',
         'microservices-tests/permission-proof/notification_permission_proof.py', 'frontend/libs/notifications',
         'frontend/apps/web-e2e/src/inbox.spec.ts']


def tree_state():
    status = git('status', '--short').splitlines()
    root = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
    tracked = git('diff', '--binary', 'HEAD', '--', *PATHS)
    untracked = [f for f in git('ls-files', '--others', '--exclude-standard', '--', *PATHS).splitlines() if f]
    digest = hashlib.sha256(tracked.encode())
    for f in sorted(untracked):  # a new file is part of the tested code, so it is part of the digest
        digest.update(f.encode())
        with open(os.path.join(root, f), 'rb') as fh:
            digest.update(hashlib.sha256(fh.read()).digest())
    images = {}
    for name in ('notification', 'gateway'):
        image_id = subprocess.check_output(
            ['docker', 'inspect', '--type', 'container', '--format', '{{.Image}}', f'fr-tech-local-{name}-1'],
            text=True).strip()
        details = json.loads(subprocess.check_output(['docker', 'image', 'inspect', image_id], text=True))[0]
        labels = details['Config']['Labels'] or {}
        images[name] = {'id': image_id, 'created': details['Created'],
                        'revision': labels.get('org.opencontainers.image.revision')}
    return {'HEAD': git('rev-parse', 'HEAD'), 'branch': git('rev-parse', '--abbrev-ref', 'HEAD'),
            'dirty_entries_in_whole_tree': len(status),
            'tracked_changes_vs_HEAD_in_notification_paths': bool(tracked),
            'untracked_files_in_notification_paths': sorted(untracked),
            'working_tree_equals_HEAD_for_notification_paths': not tracked and not untracked,
            'sha256_of_changes_and_untracked_files': digest.hexdigest(),
            'docker_images': images}


def insert(ids, key, typ, aud, recipient, sender, created, withdrawn=False, expires=None):
    i = str(uuid.uuid4())
    ids[key] = i
    rc = f"'{recipient}'" if recipient else 'NULL'
    sd = f"'{sender}'" if sender else 'NULL'
    wd = "'2026-12-14 12:30:00'" if withdrawn else 'NULL'
    ex = f"'{expires}'" if expires else 'NULL'
    notif('insert into "Notifications" ("Id","Type","Audience","RecipientId","SenderId","Title","Text","CreatedAt","WithdrawnAt","ExpiresAt") '
          f"values ('{i}','{typ}','{aud}',{rc},{sd},'{TAG} {key}','text','{created}',{wd},{ex})")


def state_rows(ua, ub):
    """Everything the service remembers about the two accounts: (user, title, read, deleted)."""
    rows = notif('select s."UserId", n."Title", s."ReadAt" is not null, s."DeletedAt" is not null '
                 'from "NotificationStates" s join "Notifications" n on n."Id" = s."NotificationId" '
                 f"where s.\"UserId\" in ('{ua}','{ub}') and n.\"Title\" like '{TAG} %' order by 1, 2")
    return rows


def row_count():
    return notif(f"select count(*) from \"Notifications\" where \"Title\" like '{TAG} %'")


@atexit.register
def cleanup():
    emails = f"'proof-a-{RUN}@example.test', 'proof-b-{RUN}@example.test'"
    users = ident(f"""select "Id" from "Identities" where "Email" in ({emails})""").splitlines()
    for user in users:
        notif(f"""delete from "NotificationStates" where "UserId" = '{uuid.UUID(user)}'""")
    notif(f"""delete from "Notifications" where "Title" like '{TAG} %'""")
    ident(f"""delete from "Identities" where "Email" in ({emails})""")
    print('left after cleanup: Identities', ident('select count(*) from "Identities"'),
          '| Notifications', notif('select count(*) from "Notifications"'))


print('== tree state ==')
print(json.dumps(tree_state(), indent=2))
print('run', RUN, datetime.now(timezone.utc).isoformat())

A, B = signup('a'), signup('b')
ja, jb = {}, {}
check('A signs in', signin(A, ja)[0] == 200)
check('B signs in', signin(B, jb)[0] == 200)
ua = ident(f"select \"Id\" from \"Identities\" where \"Email\"='{A}'")
ub = ident(f"select \"Id\" from \"Identities\" where \"Email\"='{B}'")
admin = str(uuid.uuid4())

ids = {}
insert(ids, 'update', 'Update', 'Public', None, None, '2026-12-14 12:10:00')
insert(ids, 'announce', 'Admin', 'Public', None, admin, '2026-12-14 12:09:00')
insert(ids, 'announce-nosender', 'Admin', 'Public', None, None, '2026-12-14 12:08:00')
insert(ids, 'msg-A', 'Admin', 'User', ua, admin, '2026-12-14 12:07:00')
insert(ids, 'system-A', 'Admin', 'User', ua, None, '2026-12-14 12:06:00')
insert(ids, 'msg-B', 'Admin', 'User', ub, admin, '2026-12-14 12:05:00')
insert(ids, 'withdrawn', 'Admin', 'Public', None, admin, '2026-12-14 12:04:00', withdrawn=True)
insert(ids, 'expired', 'Admin', 'Public', None, admin, '2026-12-14 12:03:00', expires='2026-01-01 00:00:00')
insert(ids, 'deleted-by-A', 'Admin', 'Public', None, admin, '2026-12-14 12:02:00')
notif(f"insert into \"NotificationStates\" (\"UserId\",\"NotificationId\",\"ReadAt\",\"DeletedAt\") values ('{ua}','{ids['deleted-by-A']}',NULL,now())")
for n in range(5):  # equal timestamps: a page boundary falls inside the tie
    insert(ids, f'tie{n}', 'Admin', 'User', ua, admin, '2026-12-14 12:00:00.123456')
ties = {ids[f'tie{n}'] for n in range(5)}
mine = lambda items: {x['title'][len(TAG) + 1:]: x for x in items if x['title'].startswith(TAG)}
MISSING = str(uuid.uuid4())


def inbox(jar, status='all', cursor=None, limit=None):
    q = f'status={status}' + (f'&cursor={cursor}' if cursor else '') + (f'&limit={limit}' if limit else '')
    st, raw, hd = call('GET', f'/Notification/inbox?{q}', jar=jar)
    return st, (json.loads(raw) if st == 200 else raw), hd


def pages(jar, status='all', limit=50, path='inbox'):
    items, cursor, n = [], None, 0
    while True:
        if path == 'inbox':
            st, body, _ = inbox(jar, status, cursor, limit)
        else:
            st, raw, _ = call('GET', f'/Notification?limit={limit}' + (f'&cursor={cursor}' if cursor else ''), jar=jar)
            body = json.loads(raw)
        assert st == 200, st
        items += body['items']
        n += 1
        cursor = body['nextCursor']
        if not cursor:
            return items, n


def counter(jar):
    return json.loads(call('GET', '/Notification/unread-count', jar=jar)[1])['count']


def titles(jar, status='all', path='inbox'):
    return set(mine(pages(jar, status, 50, path)[0]))


# ---- 1. guest ----
for m, p in [('GET', '/Notification/inbox'), ('GET', '/Notification/unread-count'), ('GET', '/Notification'),
             ('POST', f"/Notification/{ids['msg-A']}/read"), ('DELETE', f"/Notification/{ids['msg-A']}"),
             ('POST', f"/Notification/{ids['msg-A']}/restore"), ('POST', '/Notification/restore')]:
    st, _, _ = call(m, p, {'ids': []} if p == '/Notification/restore' else None)
    check(f'guest {m} {p.replace(ids["msg-A"], "{id}")} -> 401', st == 401, st)

# ---- 2. what each account sees ----
EXPECT_A = {'update', 'announce', 'announce-nosender', 'msg-A', 'system-A'} | {f'tie{n}' for n in range(5)}
EXPECT_B = {'update', 'announce', 'announce-nosender', 'msg-B'}  # plus 'deleted-by-A' (A's deletion is A's only)
ta, tb = titles(ja), titles(jb)
check('A inbox (all): public items + own messages (also without sender), nothing else', ta == EXPECT_A, sorted(ta))
check('withdrawn, expired and deleted-by-A are skipped for A', not ({'withdrawn', 'expired', 'deleted-by-A'} & ta))
EXPECT_B_FULL = EXPECT_B | {'deleted-by-A'}
check('B (all) = public incl. the one A deleted + own message; withdrawn/expired skipped', tb == EXPECT_B_FULL, sorted(tb))
ua_unread, ub_unread = titles(ja, 'unread'), titles(jb, 'unread')
check('unread = all while nothing was read (A, B)', ua_unread == EXPECT_A and ub_unread == EXPECT_B_FULL, (sorted(ua_unread), sorted(ub_unread)))
check('bell list agrees with the inbox for A and B', titles(ja, 'all', 'bell') == EXPECT_A and titles(jb, 'all', 'bell') == EXPECT_B_FULL)
check('bell counter == inbox unread (A, B)', counter(ja) == len(pages(ja, 'unread')[0]) and counter(jb) == len(pages(jb, 'unread')[0]),
      (counter(ja), counter(jb)))
st, _, hd = inbox(ja)
check('Cache-Control no-store on the inbox', 'no-store' in hd.get('cache-control', ''), hd.get('cache-control'))

# ---- 3. validation + paging ----
check('bad status -> 400', inbox(ja, 'foo')[0] == 400)
check('bad cursor -> 400', call('GET', '/Notification/inbox?cursor=%25%25%25', jar=ja)[0] == 400)
for path in ('inbox', 'bell'):
    for limit in (1, 2, 3):
        got, n = pages(ja, 'all', limit, path)
        gid = [x['id'] for x in got]
        check(f'{path} limit={limit}: no duplicate, no gap across {n} pages', len(gid) == len(set(gid)) and ties <= set(gid))

# ---- 4. foreign and non-existent ids: the same 404, nothing changes ----
before = (state_rows(ua, ub), row_count(), counter(ja), counter(jb))
answers = {}
for who, jar in (('B', jb), ('A', ja)):
    foreign = ids['msg-A'] if who == 'B' else ids['msg-B']
    for action, method, path in (('read', 'POST', '/read'), ('delete', 'DELETE', ''), ('restore', 'POST', '/restore')):
        st1, raw1, _ = call(method, f'/Notification/{foreign}{path}', jar=jar)
        st2, raw2, _ = call(method, f'/Notification/{MISSING}{path}', jar=jar)
        norm = lambda raw, i: raw.replace(i, '<id>')
        same = st1 == st2 == 404 and norm(raw1, foreign) == norm(raw2, MISSING)
        answers[f'{who} {action}'] = (st1, st2, raw1[:90])
        check(f'{who} {action}: foreign id and missing id -> the same 404 body', same, (st1, st2, norm(raw1, foreign)[:80]))
after = (state_rows(ua, ub), row_count(), counter(ja), counter(jb))
check('no state change after all refusals (states of both accounts, rows, both counters)', before == after, (before[1:], after[1:]))
for key, ident_ in (('withdrawn', ids['withdrawn']), ('expired', ids['expired'])):
    for method, path in (('DELETE', ''), ('POST', '/restore'), ('POST', '/read')):
        st, _, _ = call(method, f'/Notification/{ident_}{path}', jar=ja)
        check(f'{key} item: {method} {path or "(delete)"} -> 404', st == 404, st)
check('still no state change after withdrawn/expired attempts', state_rows(ua, ub) == before[0])

# ---- 5. a shared announcement is read per account ----
cb0 = counter(jb)
check('A reads the shared announcement', call('POST', f"/Notification/{ids['announce']}/read", jar=ja)[0] in (200, 204))
st = {x['title'][len(TAG) + 1:]: x for x in pages(ja)[0] if x['title'].startswith(TAG)}
stb = {x['title'][len(TAG) + 1:]: x for x in pages(jb)[0] if x['title'].startswith(TAG)}
check('read for A only: A sees it read, B still unread, B counter unchanged',
      st['announce']['read'] is True and stb['announce']['read'] is False and counter(jb) == cb0)
check('exactly one state row for the announcement (A)',
      notif(f"select count(*) from \"NotificationStates\" where \"NotificationId\"='{ids['announce']}'") == '1')

# ---- 6. delete / undo per account ----
rows0 = row_count()
cA, cB = counter(ja), counter(jb)
check('A deletes the shared announcement (unread one)', call('DELETE', f"/Notification/{ids['update']}", jar=ja)[0] == 204)
check('hidden for A in inbox, unread view and bell; counter -1', 'update' not in titles(ja) and 'update' not in titles(ja, 'unread')
      and 'update' not in titles(ja, 'all', 'bell') and counter(ja) == cA - 1, (cA, counter(ja)))
check('NOT hidden for B; B counter unchanged', 'update' in titles(jb) and counter(jb) == cB, (cB, counter(jb)))
check('the notification row itself stays (admin "Wysłane" list is unchanged)', row_count() == rows0)
check('delete twice -> 204 again, still one deleted state', call('DELETE', f"/Notification/{ids['update']}", jar=ja)[0] == 204 and
      notif(f"select count(*) from \"NotificationStates\" where \"UserId\"='{ua}' and \"NotificationId\"='{ids['update']}' and \"DeletedAt\" is not null") == '1')
check('A deletes an admin message addressed to A', call('DELETE', f"/Notification/{ids['msg-A']}", jar=ja)[0] == 204 and 'msg-A' not in titles(ja))
check('B cannot undo or delete it (404) and B message stays', call('POST', f"/Notification/{ids['msg-A']}/restore", jar=jb)[0] == 404
      and call('DELETE', f"/Notification/{ids['msg-A']}", jar=jb)[0] == 404 and 'msg-B' in titles(jb))
check('A undoes both: back in the inbox, counter back', call('POST', f"/Notification/{ids['update']}/restore", jar=ja)[0] == 204
      and call('POST', f"/Notification/{ids['msg-A']}/restore", jar=ja)[0] == 204
      and {'update', 'msg-A'} <= titles(ja) and counter(ja) == cA, (cA, counter(ja)))
check('undo twice -> 204, nothing deleted left for A on those two',
      call('POST', f"/Notification/{ids['update']}/restore", jar=ja)[0] == 204 and
      notif(f"select count(*) from \"NotificationStates\" where \"UserId\"='{ua}' and \"NotificationId\" in ('{ids['update']}','{ids['msg-A']}') and \"DeletedAt\" is not null") == '0')
# order after undo: the card returns in its place (server order is by creation time)
order = [x['title'][len(TAG) + 1:] for x in pages(ja)[0] if x['title'].startswith(TAG)]
check('after undo the order is the server order (update first, then announce ...)', order[:3] == ['update', 'announce', 'announce-nosender'], order[:5])
# a deleted-read item: counter unaffected
check('A reads a message: counter -1', call('POST', f"/Notification/{ids['system-A']}/read", jar=ja)[0] in (200, 204) and counter(ja) == cA - 1, (cA, counter(ja)))
c1 = counter(ja)
check('deleting an already-read message keeps the counter', call('DELETE', f"/Notification/{ids['system-A']}", jar=ja)[0] == 204 and counter(ja) == c1, (c1, counter(ja)))
check('undoing it keeps the counter too', call('POST', f"/Notification/{ids['system-A']}/restore", jar=ja)[0] == 204 and counter(ja) == c1, (c1, counter(ja)))

# ---- 7. bulk delete / restore: only ids really changed for the caller are returned ----
LIMIT = 500


def parse(raw):
    try:
        return json.loads(raw)
    except ValueError:
        return None


st, raw, _ = call('POST', '/Notification/restore', {'ids': [ids['announce'], ids['msg-B'], MISSING, ids['tie0']]}, jar=ja)
body = parse(raw) or {}
check('bulk restore of ids that are not deleted for A (own, foreign, missing) -> 200 with an empty list, no 404',
      st == 200 and body.get('restoredIds') == [], (st, raw[:120]))
unavailable = [ids['withdrawn'], ids['expired']]
for unavailable_id in unavailable:
    notif(f"""insert into "NotificationStates" ("UserId","NotificationId","DeletedAt")
              values ('{ua}','{unavailable_id}',now())""")
before = state_rows(ua, ub)
st, raw, _ = call('POST', '/Notification/restore', {'ids': unavailable}, jar=ja)
check('bulk restore leaves already hidden, withdrawn or expired notifications unchanged',
      st == 200 and (parse(raw) or {}).get('restoredIds') == [] and state_rows(ua, ub) == before, st)
st, raw, _ = call('DELETE', '/Notification?filter=all', jar=ja)
deleted_all = (parse(raw) or {}).get('deletedIds', [])
check('"delete all" returns exactly the ids hidden for A (all visible ones, nothing of B)',
      st == 200 and set(deleted_all) == {ids[k] for k in ('update', 'announce', 'announce-nosender', 'msg-A', 'system-A')} | ties
      and ids['msg-B'] not in deleted_all and ids['withdrawn'] not in deleted_all, (st, len(deleted_all)))
check('B is untouched by A\'s "delete all"', titles(jb) == EXPECT_B_FULL)
st, raw, _ = call('POST', '/Notification/restore', {'ids': deleted_all + [ids['msg-B'], MISSING]}, jar=ja)
restored = (parse(raw) or {}).get('restoredIds', [])
check('bulk restore returns exactly the ids brought back for A (foreign and missing ids are left out)',
      st == 200 and set(restored) == set(deleted_all) and ids['msg-B'] not in restored, (st, len(restored)))
check('A sees everything again after the bulk restore', titles(ja) == EXPECT_A)
st, raw, _ = call('POST', '/Notification/restore', {'ids': [str(uuid.uuid4()) for _ in range(LIMIT + 1)]}, jar=ja)
check(f'bulk restore of {LIMIT + 1} ids -> 400', st == 400, (st, raw[:100]))
st, raw, _ = call('POST', '/Notification/restore', {'ids': [str(uuid.uuid4()) for _ in range(LIMIT)]}, jar=ja)
check(f'bulk restore of exactly {LIMIT} ids is accepted', st == 200, (st, raw[:100]))

# 500 cap of "delete all": add 520 more visible rows for A, delete all, 500 newest come back, the rest stays visible.
notif('insert into "Notifications" ("Id","Type","Audience","RecipientId","SenderId","Title","Text","CreatedAt") '
      f"select gen_random_uuid(),'Admin','User','{ua}','{admin}','{TAG} bulk'||n,'text',"
      "'2026-12-15 10:00:00'::timestamp + n * interval '1 second' from generate_series(0, 519) n")
many = notif(f"select \"Id\" from \"Notifications\" where \"Title\" like '{TAG} bulk%' order by \"CreatedAt\"").split()
assert len(many) == 520
st, raw, _ = call('DELETE', '/Notification?filter=all', jar=ja)
capped = (parse(raw) or {}).get('deletedIds', [])
newest = set(many[20:])  # the 500 with the latest CreatedAt
check(f'"delete all" hides at most {LIMIT} per call: the {LIMIT} newest, and the answer lists exactly them',
      st == 200 and len(capped) == LIMIT and set(capped) == newest, (st, len(capped)))
left = int(notif(f"select count(*) from \"NotificationStates\" s join \"Notifications\" n on n.\"Id\"=s.\"NotificationId\" "
                 f"where s.\"UserId\"='{ua}' and s.\"DeletedAt\" is not null and n.\"Title\" like '{TAG} bulk%'"))
check('the 20 older rows were not hidden (they are still visible for A)', left == LIMIT, left)
st, raw, _ = call('POST', '/Notification/restore', {'ids': capped}, jar=ja)
check('one undo request restores all of them', st == 200 and len((parse(raw) or {}).get('restoredIds', [])) == LIMIT, (st, raw[:60]))
notif("delete from \"NotificationStates\" where \"UserId\"='%s'" % ua)
notif(f"delete from \"Notifications\" where \"Title\" like '{TAG} bulk%'")

# ---- 8. parallel deletes of one message: ONE state-change event, one deleted state ----
events, ready, stop = [], threading.Event(), threading.Event()


def listen():
    c = http.client.HTTPConnection('localhost', 5080, timeout=30)
    c.request('GET', '/Notification/hub?lang=pl', headers={'User-Agent': UA, 'Cookie': '; '.join(f'{k}={v}' for k, v in ja.items())})
    r = c.getresponse()
    if r.status != 200:
        events.append(('status', r.status))
        ready.set()
        return
    while not stop.is_set():
        line = r.readline()
        if not line:
            break
        line = line.decode('utf-8', 'replace')
        if line.startswith(': connected'):
            ready.set()
        if 'notificationStateChanged' in line or line.startswith('data:'):
            events.append(line.strip())
    c.close()


t = threading.Thread(target=listen, daemon=True)
t.start()
check('SSE stream of A is open', ready.wait(10) and not any(e[0] == 'status' for e in events if isinstance(e, tuple)))
time.sleep(1)
target = ids['tie1']


def simultaneous_calls(method, path, count=8):
    codes = []
    barrier = threading.Barrier(count)

    def run():
        barrier.wait()
        codes.append(call(method, path, jar=dict(ja))[0])

    workers = [threading.Thread(target=run) for _ in range(count)]
    for worker in workers:
        worker.start()
    for worker in workers:
        worker.join()
    return codes


codes = simultaneous_calls('DELETE', f'/Notification/{target}')
time.sleep(3)
deleted_events = [e for e in events if isinstance(e, str) and e.startswith('data:') and 'deleted' in e.lower() and target in e]
check('8 parallel deletes of one message: all answer 204', codes == [204] * 8, codes)
check('...but exactly ONE state-change event reaches the stream', len(deleted_events) == 1, (len(deleted_events), events[-6:]))
check('...and one deleted state row', notif(f"select count(*) from \"NotificationStates\" where \"UserId\"='{ua}' and \"NotificationId\"='{target}' and \"DeletedAt\" is not null") == '1')
before_n = len(events)
call('DELETE', f'/Notification/{target}', jar=ja)
time.sleep(2)
check('one more delete of the already hidden message sends NO event', len(events) == before_n, events[before_n:])
codes = simultaneous_calls('POST', f'/Notification/{target}/restore')
time.sleep(3)
restored_events = [e for e in events if isinstance(e, str) and e.startswith('data:') and 'restored' in e.lower() and target in e]
check('8 parallel restores of one message: all answer 204', codes == [204] * 8, codes)
check('...but exactly ONE restore event reaches the stream', len(restored_events) == 1, len(restored_events))
before_n = len(events)
call('POST', f'/Notification/{target}/restore', jar=ja)
time.sleep(2)
check('restoring a message that is not hidden sends NO event', len(events) == before_n, events[before_n:])
stop.set()

print(('FAILED' if not all(results) else 'ALL PASS'), sum(results), '/', len(results))
sys.exit(0 if all(results) else 1)
