const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const workflow = fs.readFileSync(path.join(__dirname, '../workflows/ci.yml'), 'utf8');
const jobs = Object.fromEntries([...workflow.slice(workflow.indexOf('\njobs:')).matchAll(/^  ([a-z][a-z-]*):\r?\n([\s\S]*?)(?=^  [a-z][a-z-]*:\r?$|(?![\s\S]))/gm)].map(([, id, body]) => [id, body]));

test('each core .NET gate runs in exactly one job', () => {
  const gates = {
    dotnet: ['Test Ranvier.Tests', 'Test Ranvier.CSharp.Tests', 'Test Ranvier.Wire.Tests', 'Test shared mutation observation', 'Check the vendored Thoth.Json'],
    'dotnet-traced': ['Test Ranvier.Tests, traced'],
    'docs-maps': ['Test Ranvier.Docs.Maps.Tests, traced'],
    'package-consumers': ['Check package compatibility'],
  };
  for (const [id, names] of Object.entries(gates)) {
    assert.match(jobs[id], /needs: changes/);
    for (const name of names) {
      const owners = Object.entries(jobs).filter(([, body]) => body.split(/\r?\n/).some(line => line.trim() === `- name: ${name}`)).map(([owner]) => owner);
      assert.deepEqual(owners, [id], name);
    }
  }
});

test('the untraced and traced test jobs each select one core flavour', () => {
  const commands = id => jobs[id].split(/\r?\n/).map(line => line.trim())
    .filter(line => line.startsWith('run: ./build.sh qualify '));
  assert.deepEqual(commands('dotnet'), [
    'run: ./build.sh qualify dotnet --suite Ranvier.Tests',
    'run: ./build.sh qualify dotnet --suite Ranvier.CSharp.Tests',
    'run: ./build.sh qualify dotnet --suite Ranvier.Wire.Tests',
    'run: ./build.sh qualify dotnet --suite mutation',
  ]);
  assert.deepEqual(commands('dotnet-traced'), ['run: ./build.sh qualify traced']);
  assert.deepEqual(commands('docs-maps'), ['run: ./build.sh qualify maps']);
  for (const [name, target] of [['traced', 'tests/Ranvier.Tests'], ['maps', 'docs/maps/tests']]) {
    const runner = fs.readFileSync(path.join(__dirname, '../../Build/Program.fs'), 'utf8');
    const start = runner.indexOf(`command "${name}" {`);
    assert.ok(start >= 0, name);
    const body = runner.slice(start).split(/\n\s*command "/)[0];
    assert.ok(body.includes(`dotnet test ${target} -c Release -p:RanvierTrace=true`), name);
  }
});

test('one job packs for both package consumer checks', () => {
  const checks = Object.entries(jobs)
    .filter(([, body]) => body.includes('run: ./build.sh package-compatibility')).map(([id]) => id);
  assert.deepEqual(checks, ['package-consumers']);
  assert.match(jobs['package-consumers'], /run: \.\/build\.sh package-compatibility --check-fable/);
  assert.match(jobs['package-consumers'], /dotnet-version: 8\.0\.x/);
  const runner = fs.readFileSync(path.join(__dirname, '../../Build/Program.fs'), 'utf8');
  const gate = runner.split('command "package-compatibility" {')[1].split(/\n\s*command "/)[0];
  assert.match(gate, /Tools\.restore root \[ "fickl" \]/);
});

test('required CI result waits for every verification job and rejects failed or cancelled jobs', () => {
  const needed = /needs: \[([^\]]+)\]/.exec(jobs.result)[1].split(',').map(x => x.trim()).sort();
  assert.deepEqual(needed, Object.keys(jobs).filter(id => id !== 'result').sort());
  assert.match(jobs.result, /if: always\(\)/);
  assert.match(jobs.result, /success\|skipped\) ;; \*\) exit 1/);
});
