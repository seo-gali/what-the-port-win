import {spawn} from 'node:child_process';
import {createWriteStream} from 'node:fs';
import {mkdtemp, mkdir, readFile, writeFile} from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {pipeline} from 'node:stream/promises';

const project = fileURLToPath(new URL('../', import.meta.url));
const artifacts = path.join(project, 'artifacts');
await mkdir(artifacts, {recursive: true});
const output = await mkdtemp(path.join(artifacts, 'site-verification-'));
const options = {cwd: project, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe']};
const status = {exitCode: 1};
console.log('Site E2E evidence: ' + output);

function trace(child, name) {
  const stdout = pipeline(child.stdout, createWriteStream(path.join(output, name + '.log')));
  const stderr = pipeline(child.stderr, createWriteStream(path.join(output, name + '-error.log')));
  const closed = new Promise(resolve => child.once('close', (code, signal) => resolve({code, signal})));
  return Promise.all([closed, stdout, stderr]).then(([result]) => result);
}

function waitForServer(server) {
  return new Promise((resolve, reject) => {
    let output = '';
    const timer = setTimeout(() => finish(new Error('Preview server did not start within 15 seconds.')), 15_000);
    function finish(error, port) {
      clearTimeout(timer);
      server.off('close', onClose);
      server.stdout.off('data', onData);
      if (error) reject(error);
      else resolve(port);
    }
    function onClose(code) {
      finish(new Error('Preview server exited before it was ready (' + code + ').'));
    }
    function onData(chunk) {
      output += chunk.toString();
      const match = /^Local: http:\/\/127\.0\.0\.1:(\d+)\r?\n/m.exec(output);
      if (match) finish(null, match[1]);
    }
    server.once('close', onClose);
    server.stdout.on('data', onData);
  });
}

const server = spawn(process.execPath, ['scripts/serve-site.mjs', '0'], options);
server.on('error', error => { status.serverError = error.message; });
const serverLog = trace(server, 'site-server');
try {
  const port = await waitForServer(server);
  const check = spawn(process.execPath, ['scripts/check-site.mjs', port, output], options);
  check.on('error', error => { status.checkError = error.message; });
  const result = await trace(check, 'check-site');
  status.exitCode = result.code ?? 1;
  if (status.exitCode !== 0) {
    throw new Error('Site E2E failed (' + (result.signal ?? status.exitCode) + '). See check-site-error.log.');
  }
  const report = JSON.parse(await readFile(path.join(output, 'site-checks.json'), 'utf8'));
  status.passed = report.passed;
  console.log(status.passed + ' site checks passed');
} catch (error) {
  status.exitCode ||= 1;
  status.error = error.message;
  console.error(error.message);
} finally {
  server.kill();
  await serverLog;
  await writeFile(path.join(output, 'site-status.json'), JSON.stringify(status, null, 2) + '\n');
  process.exitCode = status.exitCode;
}
