import { emailSchema, loginSchema, resetPasswordSchema } from './form-schemas';

const valid = { password: 'haslo1234', confirmPassword: 'haslo1234' };

function messages(result: {
  success: boolean;
  error?: { issues: { message: string }[] };
}) {
  return result.error?.issues.map((issue) => issue.message) ?? [];
}

describe('form schemas', () => {
  it('accepts a valid new password and a valid address', () => {
    expect(resetPasswordSchema.safeParse(valid).success).toBe(true);
    expect(emailSchema.safeParse({ email: 'ala@example.pl' }).success).toBe(
      true,
    );
  });

  it('uses translation keys as messages', () => {
    expect(
      messages(
        loginSchema.safeParse({ email: '', password: '', remember: false }),
      ),
    ).toEqual(['auth.errors.emailRequired', 'auth.errors.passwordRequired']);
    expect(
      messages(
        loginSchema.safeParse({ email: 'x', password: 'a', remember: false }),
      ),
    ).toEqual(['auth.errors.emailInvalid']);
  });

  it('registration asks only for the address, the password has a hint', () => {
    expect(Object.keys(emailSchema.shape)).toEqual(['email']);
    expect(
      messages(
        resetPasswordSchema.safeParse({ ...valid, password: 'bezcyfry!' }),
      ),
    ).toEqual(['auth.errors.passwordWeak']);
  });

  it('caps the e-mail at 254 and a new password at 128 characters', () => {
    const longPassword = '1' + 'a'.repeat(128);
    expect(
      messages(
        resetPasswordSchema.safeParse({
          password: longPassword,
          confirmPassword: longPassword,
        }),
      ),
    ).toEqual(['auth.errors.passwordTooLong']);
    expect(
      resetPasswordSchema.safeParse({
        password: longPassword.slice(1),
        confirmPassword: longPassword.slice(1),
      }).success,
    ).toBe(false);
    expect(
      messages(
        loginSchema.safeParse({
          email: `${'a'.repeat(250)}@x.pl`,
          password: 'a',
          remember: false,
        }),
      ),
    ).toEqual(['auth.errors.emailTooLong']);
  });
});
