import {execFileSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {mkdir, writeFile} from 'node:fs/promises';
import path from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {fileURLToPath} from 'node:url';

const project = fileURLToPath(new URL('../', import.meta.url));
const site = 'https://seo-gali.github.io/what-the-port-win/';
const actions = 'https://api.github.com/repos/seo-gali/what-the-port-win/actions/runs';
const [revision = 'HEAD', wait = '180'] = process.argv.slice(2);
if (!/^\d+$/.test(wait) || Number(wait) > 900 || process.argv.length > 4) {
  throw new Error('Usage: node scripts/verify-pages.mjs [commit-or-tag] [0-900 wait seconds]');
}

function git(...args) {
  return execFileSync('git', args, {cwd: project, windowsHide: true, maxBuffer: 16 * 1024 * 1024});
}

const hash = bytes => createHash('sha256').update(bytes).digest('hex');
const commit = git('rev-parse', '--verify', '--end-of-options', revision + '^{commit}').toString().trim();
const downloadInfo = git('show', commit + ':docs/downloads/EXE-INFO.json');
const {version} = JSON.parse(downloadInfo).executable;
if (!/^\d+\.\d+\.\d+(?:\.\d+)?$/.test(version)) throw new Error('Invalid release version in committed EXE-INFO.json.');
const files = [
  'index.html', 'guide.html', 'license.html', '404.html', 'sitemap.xml',
  'downloads/WhatThePort.exe', 'downloads/WhatThePort-Windows-x64.zip', 'downloads/SHA256SUMS.txt',
  'downloads/EXE-INFO.json', 'downloads/PACKAGE-INFO.json', 'downloads/ANTIVIRUS-INFO.json',
  'downloads/VIRUSTOTAL-' + version + '.json', 'downloads/FUNCTIONAL-TESTS-' + version + '.json'
];
const expected = files.map(file => ({file, sha256: hash(git('show', commit + ':docs/' + file))}));
const output = path.join(project, 'artifacts', 'pages-verification-' + commit + '.json');

function get(url) {
  return fetch(url, {
    redirect: 'manual', signal: AbortSignal.timeout(20_000),
    headers: {'User-Agent': 'WhatThePort-Pages-verification', 'Cache-Control': 'no-cache'}
  });
}

async function verifyFile(item) {
  const url = new URL(item.file, site);
  url.searchParams.set('verification', commit);
  const response = await get(url);
  if (response.status !== 200) throw new Error('HTTP ' + response.status);
  const bytes = Buffer.from(await response.arrayBuffer());
  const sha256 = hash(bytes);
  return {...item, actualSha256: sha256, bytes: bytes.length, matches: sha256 === item.sha256};
}

async function attempt() {
  const report = {commit, version, checkedAtUtc: new Date().toISOString(), passed: false};
  try {
    const response = await get(actions + '?head_sha=' + commit);
    if (!response.ok) throw new Error('GitHub Actions API HTTP ' + response.status);
    const {workflow_runs: runs} = await response.json();
    const pages = runs.find(run => run.head_sha === commit && run.name.toLowerCase() === 'pages build and deployment');
    if (!pages) throw new Error('No Pages workflow run found for this commit.');
    report.workflow = {id: pages.id, url: pages.html_url, status: pages.status, conclusion: pages.conclusion};
    if (pages.conclusion !== 'success') throw new Error('Pages workflow: ' + (pages.conclusion ?? pages.status));

    const missing = new URL('__release-verification-missing-' + commit, site);
    const results = await Promise.allSettled([...expected.map(verifyFile), get(missing)]);
    const absent = results.pop();
    report.files = results.map((result, i) => result.status === 'fulfilled' ? result.value :
      {...expected[i], matches: false, error: result.reason.message});
    if (absent.status === 'fulfilled') {
      report.missingStatus = absent.value.status;
      await absent.value.body?.cancel();
    } else {
      report.missingError = absent.reason.message;
    }
    report.passed = report.files.every(file => file.matches) && report.missingStatus === 404;
  } catch (error) {
    report.error = error.message;
  }
  return report;
}

const deadline = Date.now() + Number(wait) * 1000;
let report = await attempt();
while (!report.passed && Date.now() < deadline) {
  if (report.workflow?.conclusion && report.workflow.conclusion !== 'success') break;
  await delay(Math.min(10_000, deadline - Date.now()));
  report = await attempt();
}
await mkdir(path.dirname(output), {recursive: true});
await writeFile(output, JSON.stringify(report, null, 2) + '\n');
console.log('Pages evidence: ' + output);
if (report.passed) {
  console.log('PASS Pages: ' + report.files.length + ' files match ' + commit + '; missing route returned HTTP 404.');
} else {
  if (report.error) console.error(report.error);
  for (const file of report.files ?? []) {
    if (!file.matches) console.error('FAIL ' + file.file + ': ' + (file.error ?? 'SHA-256 mismatch'));
  }
  if (report.files && report.missingStatus !== 404) console.error('Missing route: ' + (report.missingError ?? report.missingStatus));
  process.exitCode = 1;
}
