import { spawn } from 'node:child_process';
import { createWriteStream } from 'node:fs';
import { mkdir, mkdtemp, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { pipeline } from 'node:stream/promises';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const artifacts = path.join(root, 'artifacts');
const cases = JSON.parse(await readFile(path.join(root, 'tests/regressions.json'), 'utf8'));
const suites = {
  app: 'test.ps1',
  single: 'test-single-file.ps1',
  package: 'test-package.ps1',
  resources: 'test-resources.mjs',
  site: 'test-site-e2e.mjs'
};
const ids = new Set();
const expected = new Map(Object.keys(suites).map(name => [name, new Set()]));
for (const item of cases) {
  const proof = item.reproduction;
  if (!item.incident?.trim() || !Array.isArray(item.suites) || !item.suites.length ||
      new Set(item.suites).size !== item.suites.length || item.suites.some(s => !expected.has(s)) ||
      (item.also !== undefined && !Array.isArray(item.also)) ||
      (proof !== null && (!item.fix || !proof?.source?.trim() || !proof.failure?.trim()))) {
    throw new Error('Invalid regression case ' + item.id);
  }
  for (const tag of [item.id, ...(item.also ?? [])]) {
    if (typeof tag !== 'string' || !/^[A-Z]+$/.test(tag) || ids.has(tag)) {
      throw new Error('Invalid or duplicate assertion ID ' + tag);
    }
    ids.add(tag);
    for (const suite of item.suites) expected.get(suite).add(tag);
  }
}
if (!cases.length) throw new Error('Missing regression history');
await mkdir(artifacts, {recursive: true});
const out = await mkdtemp(path.join(artifacts, 'regressions-'));
console.log('Regression evidence: ' + out);

async function run(name, file) {
  const ps = file.endsWith('.ps1');
  const script = path.join('scripts', file);
  const args = ps ? ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script] : [script];
  const child = spawn(ps ? 'powershell.exe' : process.execPath, args,
    {cwd: root, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe']});
  const done = new Promise((resolve, reject) => {
    child.once('error', reject);
    child.once('close', (code, signal) => resolve({code, signal}));
  });
  const log = path.join(out, name + '.log');
  const [result] = await Promise.all([done,
    pipeline(child.stdout, createWriteStream(log)),
    pipeline(child.stderr, createWriteStream(path.join(out, name + '.err')))]);
  const output = await readFile(log, 'utf8');
  let passes = output.split(/\r?\n/).filter(l => l.startsWith('PASS ')).map(l => l.slice(5));
  if (name === 'site' && result.code === 0) {
    const location = /^Site E2E evidence: (.+)$/m.exec(output)?.[1].trim();
    if (!location || path.dirname(location) !== artifacts) throw new Error('Site evidence missing');
    result.evidence = location;
    const site = JSON.parse(await readFile(path.join(location, 'site-checks.json'), 'utf8'));
    if (!site.results.length || site.results.some(r => r.passed !== true)) throw new Error('Site checks incomplete');
    passes = site.results.map(r => r.name);
  }
  // Only explicit IDs at the start of successful assertions count.
  const hits = new Set();
  for (const pass of passes) {
    const tags = pass.match(/^(?:\[[A-Z]+\] )+/)?.[0] ?? '';
    for (const [, id] of tags.matchAll(/\[([A-Z]+)\]/g)) hits.add(id);
  }
  result.executed = [...hits].sort();
  result.missing = [...expected.get(name)].filter(id => !hits.has(id));
  result.unknown = result.executed.filter(id => !expected.get(name).has(id));
  result.ok = result.code === 0 && passes.length > 0 && !result.missing.length && !result.unknown.length;
  return result;
}

const runs = {};
for (const [name, file] of Object.entries(suites)) {
  try {
    runs[name] = await run(name, file);
  } catch (error) {
    runs[name] = {ok:false, error:error.message, executed:[]};
  }
  const result = runs[name];
  console.log(name, result.ok ? 'PASS' : 'FAIL', result.error ?? result.code,
    result.missing?.length ? 'missing ' + result.missing.join(', ') : '',
    result.unknown?.length ? 'unknown ' + result.unknown.join(', ') : '');
  await writeFile(path.join(out, 'runs.json'), JSON.stringify(runs, null, 2));
}
const results = cases.map(item => {
  const passed = item.suites.every(s => runs[s].ok);
  return {...item, passed, covered:passed && !!item.reproduction};
});
const covered = results.filter(c => c.covered).length;
const unverified = results.filter(c => !c.reproduction).map(c => c.id);
const ok = Object.values(runs).every(r => r.ok) && 10 * covered >= 9 * results.length;
await writeFile(path.join(out, 'report.json'),
  JSON.stringify({ok, covered, total:results.length, unverified, runs, results}, null, 2) + '\n');
console.log('Historical failures covered: ' + covered + '/' + results.length);
if (unverified.length) console.log('No confirmed reproduction: ' + unverified.join(', '));
if (!ok) process.exitCode = 1;
