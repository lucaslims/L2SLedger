// Checks Requirement 8.3 of the security-vulnerabilities-remediation spec (task 17.4).
//
// Every external `uses:` value under .github (workflows, composite actions, reusable workflow
// calls) must pin the action to a 40-character lowercase hexadecimal commit SHA after the `@`,
// for example `actions/checkout@11d5960a326750d5838078e36cf38b85af677262`.
//
// Local actions (`./...`) and Docker references (`docker://...`) are counted and skipped.
// The script parses each YAML file and walks every mapping, so `uses` keys are found wherever
// they appear, and text inside `run:` blocks or comments is ignored. It never edits files.
//
// Usage (from the repository root):
//   node .github/scripts/check-action-pins.mjs
//
// Requirements: js-yaml in frontend/node_modules (run `npm ci` in frontend/).
//
// Exit codes: 0 all external actions are pinned, 1 at least one external action is not pinned
// or a file does not parse, 2 setup error (js-yaml missing, no YAML files or no external actions found).

import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const EXIT_OK = 0;
const EXIT_FAIL = 1;
const EXIT_SETUP = 2;

const scriptDir = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(scriptDir, '..', '..');
const githubDir = path.join(repoRoot, '.github');

// owner/repo (optionally owner/repo/subpath) followed by @ and exactly 40 lowercase hex characters.
const PINNED_SHA = /^[A-Za-z0-9_.-]+\/[A-Za-z0-9_./-]+@[0-9a-f]{40}$/;

class SetupError extends Error {}

function loadJsYaml() {
  const requireFromFrontend = createRequire(path.join(repoRoot, 'frontend', 'package.json'));
  try {
    return requireFromFrontend('js-yaml');
  } catch {
    throw new SetupError('js-yaml not found under frontend/node_modules. Run "npm ci" in frontend/.');
  }
}

function listYamlFiles(dir) {
  if (!existsSync(dir)) return [];
  const files = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      files.push(...listYamlFiles(full));
    } else if (/\.ya?ml$/i.test(entry.name)) {
      files.push(full);
    }
  }
  return files;
}

// Collects the string value of every `uses` key in the parsed document.
function collectUses(node, found) {
  if (Array.isArray(node)) {
    for (const item of node) collectUses(item, found);
    return found;
  }
  if (node && typeof node === 'object') {
    for (const [key, value] of Object.entries(node)) {
      if (key === 'uses' && typeof value === 'string') {
        found.push(value);
      } else {
        collectUses(value, found);
      }
    }
  }
  return found;
}

// 1-based line number of the first line that holds this `uses:` value, or 0 if not found.
function lineOf(raw, value) {
  const index = raw.split(/\r?\n/).findIndex((line) => line.includes('uses:') && line.includes(value));
  return index === -1 ? 0 : index + 1;
}

function main() {
  const yaml = loadJsYaml();
  const files = listYamlFiles(githubDir).sort();
  if (files.length === 0) {
    throw new SetupError(`no YAML files found under ${path.relative(repoRoot, githubDir)}`);
  }

  let external = 0;
  let local = 0;
  let docker = 0;
  let failures = 0;

  for (const file of files) {
    const rel = path.relative(repoRoot, file);
    const raw = readFileSync(file, 'utf8');

    let doc;
    try {
      doc = yaml.load(raw);
    } catch (err) {
      failures += 1;
      console.log(`FAIL  ${rel}: YAML parse error: ${err.message}`);
      continue;
    }

    for (const value of collectUses(doc, [])) {
      if (value.startsWith('./')) {
        local += 1;
        continue;
      }
      if (value.startsWith('docker://')) {
        docker += 1;
        continue;
      }
      external += 1;
      if (PINNED_SHA.test(value)) continue;
      failures += 1;
      console.log(`FAIL  ${rel}:${lineOf(raw, value)}  uses: ${value}  (expected owner/repo@<40 lowercase hex>)`);
    }
  }

  if (external === 0) {
    throw new SetupError('no external uses: values found, so the check has nothing to verify');
  }

  const verdict = failures === 0 ? 'PASS' : 'FAIL';
  console.log(`${verdict}  ${external} external uses: values checked in ${files.length} YAML files; `
    + `${local} local and ${docker} docker references skipped; ${failures} failure(s)`);
  return failures === 0 ? EXIT_OK : EXIT_FAIL;
}

try {
  process.exitCode = main();
} catch (err) {
  const label = err instanceof SetupError ? 'setup error' : 'unexpected error';
  console.error(`${label}: ${err.message}`);
  process.exitCode = EXIT_SETUP;
}
