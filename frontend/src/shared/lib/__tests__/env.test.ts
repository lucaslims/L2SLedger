import { afterEach, describe, expect, it, vi } from 'vitest';
import { getEnv } from '@/shared/lib/env';

const KEY = 'VITE_EMAIL_VERIFICATION_RESEND_COOLDOWN';

describe('getEnv', () => {
  afterEach(() => {
    delete window.__ENV__;
    vi.unstubAllEnvs();
  });

  it('prefers the runtime value in window.__ENV__ over import.meta.env', () => {
    vi.stubEnv(KEY, '90');
    window.__ENV__ = { [KEY]: '30' };

    expect(getEnv(KEY)).toBe('30');
  });

  it('falls back to import.meta.env in test mode when the runtime does not define the key', () => {
    vi.stubEnv(KEY, '90');
    window.__ENV__ = {};

    expect(getEnv(KEY)).toBe('90');
  });

  it('returns undefined when neither the runtime nor import.meta.env defines the key', () => {
    window.__ENV__ = {};

    expect(getEnv('VITE_CHAVE_AUSENTE_NO_TESTE')).toBeUndefined();
  });

  it('ignores import.meta.env when DEV is false, as in a production build', () => {
    vi.stubEnv('DEV', false);
    vi.stubEnv(KEY, '90');

    expect(getEnv(KEY)).toBeUndefined();

    window.__ENV__ = { [KEY]: '30' };
    expect(getEnv(KEY)).toBe('30');
  });
});
