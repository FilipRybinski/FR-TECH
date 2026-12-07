import { auditLine, blockUntil } from './user-detail-page';
import { recipientsFromState } from '../compose/recipients';

describe('blockUntil', () => {
  const now = new Date('2026-12-06T12:00:00Z');

  it('adds the chosen time to now, in UTC', () => {
    expect(blockUntil('day', now)).toBe('2026-12-07T12:00:00.000Z');
    expect(blockUntil('month', now)).toBe('2027-01-05T12:00:00.000Z');
  });

  it('has no end for an indefinite block', () => {
    expect(blockUntil('forever', now)).toBeNull();
  });
});

describe('auditLine', () => {
  it('shows a role change with both roles and the administrator', () => {
    expect(
      auditLine({
        id: 'a1',
        action: 'role-changed',
        details: { from: 'User', to: 'Administrator' },
        actor: { id: 'x', name: 'Anna Nowak' },
        at: '2026-12-06T12:00:00Z',
      }),
    ).toEqual({
      id: 'a1',
      key: 'admin.audit.role-changed',
      params: { from: 'User', to: 'Administrator' },
      actor: 'Anna Nowak',
      at: '2026-12-06T12:00:00Z',
    });
  });

  it('names an action it does not know', () => {
    const line = auditLine({
      id: 'a2',
      action: 'password-reset',
      details: null,
      actor: null,
      at: 'x',
    });
    expect(line.key).toBe('admin.audit.other');
    expect(line.params).toEqual({ action: 'password-reset' });
    expect(line.actor).toBeNull();
  });
});

describe('recipientsFromState', () => {
  it('takes recipients from the navigation state and ignores anything else', () => {
    const recipients = [
      { id: 'u1', name: 'Anna Nowak', email: 'anna@example.com' },
    ];
    expect(recipientsFromState({ recipients })).toEqual(recipients);
    expect(recipientsFromState({ recipients: 'x' })).toEqual([]);
    expect(recipientsFromState(null)).toEqual([]);
  });
});
