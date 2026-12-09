import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  collectViteValuesFromEnv,
  createSentinels,
  listTypedViteVars,
  redact,
  scanDirectory,
} from './verify-bundle-env.mjs';

const scriptsDir = path.dirname(fileURLToPath(import.meta.url));
const SCRIPT = path.join(scriptsDir, 'verify-bundle-env.mjs');
const VITE_ENV_TYPES = path.join(scriptsDir, '..', 'src', 'vite-env.d.ts');

const TOKEN = 'testtoken';
const SENTINELS = createSentinels(['VITE_API_BASE_URL', 'VITE_FIREBASE_API_KEY'], TOKEN);
const SENTINEL_VALUE = SENTINELS.VITE_API_BASE_URL;
// "AIza" seguido de exatamente 35 caracteres do conjunto [0-9A-Za-z_-]
const AIZA_KEY = 'AIza0123456789abcdefghijklmnopqrstuvwxy';

/** Ambiente do processo sem nenhuma variável VITE_*, para que o resultado não dependa do shell do desenvolvedor. */
function envWithout(extra: Record<string, string> = {}): NodeJS.ProcessEnv {
  const env: NodeJS.ProcessEnv = {};
  for (const [key, value] of Object.entries(process.env)) {
    if (!key.startsWith('VITE_')) env[key] = value;
  }
  return { ...env, ...extra };
}

describe('listTypedViteVars', () => {
  it('reads the VITE_* names declared in the real vite-env.d.ts', () => {
    const names = listTypedViteVars(fs.readFileSync(VITE_ENV_TYPES, 'utf8'));
    expect(names).toEqual(
      expect.arrayContaining([
        'VITE_API_BASE_URL',
        'VITE_FIREBASE_API_KEY',
        'VITE_FIREBASE_APP_ID',
        'VITE_FIREBASE_AUTH_DOMAIN',
      ]),
    );
    expect(names.every((name) => name.startsWith('VITE_'))).toBe(true);
  });

  it('throws when the source declares no VITE_* names', () => {
    expect(() => listTypedViteVars('interface ImportMetaEnv { readonly MODE: string }')).toThrow();
  });
});

describe('createSentinels', () => {
  it('gives every name a distinct value that does not contain another value', () => {
    const values = Object.values(createSentinels(['VITE_A', 'VITE_A_B', 'VITE_AB'], TOKEN));
    expect(new Set(values).size).toBe(values.length);
    for (const value of values) {
      for (const other of values.filter((candidate) => candidate !== value)) {
        expect(other.includes(value)).toBe(false);
      }
    }
  });
});

describe('scanDirectory with fixtures', () => {
  let fixtureDir: string;

  beforeEach(() => {
    fixtureDir = fs.mkdtempSync(path.join(os.tmpdir(), 'verify-bundle-env-test-'));
  });

  afterEach(() => {
    fs.rmSync(fixtureDir, { recursive: true, force: true });
  });

  it('fails when a file contains a sentinel value', () => {
    fs.mkdirSync(path.join(fixtureDir, 'assets'));
    fs.writeFileSync(
      path.join(fixtureDir, 'assets', 'index-abc.js'),
      `const config = { api: "${SENTINEL_VALUE}" };`,
    );

    const { filesScanned, findings } = scanDirectory(fixtureDir, { values: SENTINELS });

    expect(filesScanned).toBe(1);
    expect(findings).toEqual([{ file: 'assets/index-abc.js', variable: 'VITE_API_BASE_URL' }]);
  });

  it('passes when no file contains a sentinel value or an AIza key', () => {
    fs.writeFileSync(path.join(fixtureDir, 'clean.js'), 'const config = { api: "/api" };');

    const { filesScanned, findings } = scanDirectory(fixtureDir, {
      values: SENTINELS,
      checkAizaPattern: true,
    });

    expect(filesScanned).toBe(1);
    expect(findings).toEqual([]);
  });

  it('fails when a file contains an AIza key even without a sentinel', () => {
    fs.writeFileSync(path.join(fixtureDir, 'bundle.js'), `const key = "${AIZA_KEY}";`);

    const { findings } = scanDirectory(fixtureDir, { values: {}, checkAizaPattern: true });

    expect(findings).toEqual([{ file: 'bundle.js', pattern: 'AIza' }]);
  });

  it('ignores AIza-like strings shorter than 35 characters after the prefix', () => {
    fs.writeFileSync(path.join(fixtureDir, 'short.js'), `const key = "AIza${'a'.repeat(34)}";`);

    const { findings } = scanDirectory(fixtureDir, { values: {}, checkAizaPattern: true });

    expect(findings).toEqual([]);
  });
});

describe('collectViteValuesFromEnv', () => {
  it('keeps VITE_* values of sufficient length and reports short ones by name', () => {
    const { values, skipped } = collectViteValuesFromEnv({
      VITE_API_BASE_URL: 'https://api.example.test',
      VITE_ENABLE_DEVTOOLS: 'true',
      VITE_EMPTY: '',
      OTHER_VAR: 'not-vite-value-long',
    });

    expect(values).toEqual({ VITE_API_BASE_URL: 'https://api.example.test' });
    expect(skipped).toEqual(['VITE_ENABLE_DEVTOOLS']);
  });
});

describe('redact', () => {
  it('replaces sentinel values with variable names', () => {
    const text = `build failed near ${SENTINEL_VALUE} in chunk`;
    const result = redact(text, SENTINELS);

    expect(result).not.toContain(SENTINEL_VALUE);
    expect(result).toContain('VITE_API_BASE_URL');
  });
});

describe('verify-bundle-env CLI in --scan-only mode', () => {
  let fixtureDir: string;

  beforeEach(() => {
    fixtureDir = fs.mkdtempSync(path.join(os.tmpdir(), 'verify-bundle-env-cli-'));
  });

  afterEach(() => {
    fs.rmSync(fixtureDir, { recursive: true, force: true });
  });

  function runScan(dir: string, env: NodeJS.ProcessEnv) {
    return spawnSync(process.execPath, [SCRIPT, '--scan-only', dir], {
      env,
      encoding: 'utf8',
    });
  }

  it('exits 1, names the variable and file, and does not print the value', () => {
    fs.writeFileSync(path.join(fixtureDir, 'leak.js'), `const api = "${SENTINEL_VALUE}";`);

    const result = runScan(fixtureDir, envWithout({ VITE_API_BASE_URL: SENTINEL_VALUE }));
    const output = `${result.stdout}${result.stderr}`;

    expect(result.status).toBe(1);
    expect(output).toContain('VITE_API_BASE_URL');
    expect(output).toContain('leak.js');
    expect(output).not.toContain(SENTINEL_VALUE);
  });

  it('exits 0 for a clean directory', () => {
    fs.writeFileSync(path.join(fixtureDir, 'clean.js'), 'const api = "/api";');

    const result = runScan(fixtureDir, envWithout({ VITE_API_BASE_URL: SENTINEL_VALUE }));

    expect(result.status).toBe(0);
  });

  it('exits 2 when no VITE_* value is present to search for', () => {
    fs.writeFileSync(path.join(fixtureDir, 'clean.js'), 'const api = "/api";');

    const result = runScan(fixtureDir, envWithout());

    expect(result.status).toBe(2);
  });
});
