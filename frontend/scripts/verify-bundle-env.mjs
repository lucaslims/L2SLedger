/**
 * verify-bundle-env.mjs
 *
 * Confirma que valores de variáveis VITE_* não chegam aos arquivos gerados.
 *
 * Modo padrão (`npm run verify:bundle-env`):
 *   faz um build de teste com um valor sentinela distinto para cada VITE_* declarada em
 *   src/vite-env.d.ts, mais VITE_SENTINEL_UNLISTED, e procura cada sentinela e o padrão
 *   de chave de API do Google (AIza...) nos arquivos gerados. O diretório de saída é
 *   temporário e é removido ao final.
 *
 * Modo `--scan-only <dir>`:
 *   procura, dentro de <dir>, os valores das variáveis VITE_* presentes no ambiente.
 *
 * Códigos de saída: 0 sem achados, 1 com achados, 2 erro de uso ou de execução.
 * Só nomes de variáveis e de arquivos são impressos. Valores nunca são impressos.
 */

import { spawnSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const FRONTEND_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const VITE_ENV_TYPES_FILE = path.join(FRONTEND_ROOT, 'src', 'vite-env.d.ts');
const VITE_BIN = path.join(FRONTEND_ROOT, 'node_modules', 'vite', 'bin', 'vite.js');

export const UNLISTED_SENTINEL_NAME = 'VITE_SENTINEL_UNLISTED';
export const AIZA_PATTERN = /AIza[0-9A-Za-z_-]{35}/;
export const MIN_SCAN_VALUE_LENGTH = 8;

/** Extrai os nomes `VITE_*` declarados como `readonly` em vite-env.d.ts. */
export function listTypedViteVars(declarationSource) {
  const names = [...declarationSource.matchAll(/^\s*readonly\s+(VITE_[A-Z0-9_]+)\??\s*:/gm)].map(
    (match) => match[1],
  );
  if (names.length === 0) {
    throw new Error('nenhuma variável VITE_* declarada em vite-env.d.ts');
  }
  return [...new Set(names)];
}

/** Um valor sentinela por nome. Cada valor contém o nome e um token, então nenhum é substring de outro. */
export function createSentinels(names, token = randomBytes(8).toString('hex')) {
  return Object.fromEntries(names.map((name) => [name, `L2SSENTINEL_${name}_${token}`]));
}

/** Valores `VITE_*` do ambiente que têm tamanho suficiente para uma busca confiável. */
export function collectViteValuesFromEnv(env = process.env) {
  const values = {};
  const skipped = [];
  for (const [name, value] of Object.entries(env)) {
    if (!name.startsWith('VITE_') || !value) continue;
    if (value.length < MIN_SCAN_VALUE_LENGTH) {
      skipped.push(name);
    } else {
      values[name] = value;
    }
  }
  return { values, skipped };
}

/** Substitui cada valor por um marcador com o nome da variável. Usado em qualquer texto impresso. */
export function redact(text, values) {
  let result = text;
  for (const [name, value] of Object.entries(values)) {
    if (value) result = result.split(value).join(`<valor de ${name} ocultado>`);
  }
  return result;
}

function collectFiles(dir) {
  const files = [];
  const walk = (current) => {
    for (const entry of fs.readdirSync(current, { withFileTypes: true })) {
      const full = path.join(current, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.isFile()) files.push(full);
    }
  };
  walk(dir);
  return files;
}

/**
 * Procura os valores (bytes exatos) e, se pedido, o padrão AIza em cada arquivo de `dir`.
 * Achados trazem o caminho relativo e o nome da variável ou do padrão, nunca o valor.
 */
export function scanDirectory(dir, { values = {}, checkAizaPattern = false } = {}) {
  const files = collectFiles(dir);
  const entries = Object.entries(values).filter(([, value]) => value);
  const findings = [];

  for (const file of files) {
    const buffer = fs.readFileSync(file);
    const relative = path.relative(dir, file).split(path.sep).join('/');

    for (const [name, value] of entries) {
      if (buffer.includes(Buffer.from(value, 'utf8'))) {
        findings.push({ file: relative, variable: name });
      }
    }

    if (checkAizaPattern && AIZA_PATTERN.test(buffer.toString('latin1'))) {
      findings.push({ file: relative, pattern: 'AIza' });
    }
  }

  return { filesScanned: files.length, findings };
}

function formatFinding(finding) {
  return finding.variable
    ? `FALHA: variável ${finding.variable} encontrada em ${finding.file}`
    : `FALHA: padrão de chave de API do Google (AIza...) encontrado em ${finding.file}`;
}

function report(findings, filesScanned, scope) {
  if (findings.length === 0) {
    console.log(`OK: nenhum valor sentinela ou padrão AIza em ${filesScanned} arquivo(s) (${scope}).`);
    return 0;
  }
  for (const finding of findings) {
    console.error(formatFinding(finding));
  }
  console.error(`FALHA: ${findings.length} achado(s) em ${scope}. Nenhum valor foi impresso.`);
  return 1;
}

function lastLines(text, count = 20) {
  return text.split(/\r?\n/).filter(Boolean).slice(-count).join('\n');
}

function runDefault() {
  const names = listTypedViteVars(fs.readFileSync(VITE_ENV_TYPES_FILE, 'utf8'));
  const sentinels = createSentinels([...names, UNLISTED_SENTINEL_NAME]);
  const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'verify-bundle-env-'));
  const outDir = path.join(tmpRoot, 'dist');

  try {
    const build = spawnSync(process.execPath, [VITE_BIN, 'build', '--outDir', outDir], {
      cwd: FRONTEND_ROOT,
      env: { ...process.env, ...sentinels },
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });

    if (build.error || build.status !== 0) {
      const output = `${build.stdout ?? ''}\n${build.stderr ?? ''}`;
      console.error(`Erro: o build de teste falhou (código ${build.status ?? 'desconhecido'}).`);
      console.error(redact(lastLines(output), sentinels));
      return 2;
    }

    const { filesScanned, findings } = scanDirectory(outDir, {
      values: sentinels,
      checkAizaPattern: true,
    });
    return report(findings, filesScanned, `build de teste com ${names.length + 1} sentinelas`);
  } finally {
    fs.rmSync(tmpRoot, { recursive: true, force: true });
  }
}

function runScanOnly(dirArg) {
  const dir = path.resolve(dirArg);
  if (!fs.existsSync(dir) || !fs.statSync(dir).isDirectory()) {
    console.error(`Erro: diretório não encontrado: ${dirArg}`);
    return 2;
  }

  const { values, skipped } = collectViteValuesFromEnv();
  for (const name of skipped) {
    console.error(`AVISO: ${name} ignorada, valor com menos de ${MIN_SCAN_VALUE_LENGTH} caracteres.`);
  }
  const count = Object.keys(values).length;
  if (count === 0) {
    console.error('Erro: nenhuma variável VITE_* com valor no ambiente. Não há o que procurar.');
    return 2;
  }

  const { filesScanned, findings } = scanDirectory(dir, { values });
  return report(findings, filesScanned, `varredura de ${dirArg} com ${count} variáveis VITE_*`);
}

export function runCli(args) {
  try {
    if (args.length === 0) return runDefault();
    if (args.length === 2 && args[0] === '--scan-only') return runScanOnly(args[1]);
    console.error('Uso: node scripts/verify-bundle-env.mjs [--scan-only <diretório>]');
    return 2;
  } catch (error) {
    console.error(`Erro: ${error.message}`);
    return 2;
  }
}

const isDirectRun =
  process.argv[1] !== undefined &&
  pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url;

if (isDirectRun) {
  process.exitCode = runCli(process.argv.slice(2));
}
