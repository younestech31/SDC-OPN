#!/usr/bin/env node
// Build disposable synthetic fixtures using the actual merged source for each
// historical schema. This runs in CI with full git history and .NET available.
import { spawnSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const output = process.argv[2] ? path.resolve(process.argv[2]) : null;
if (!output) throw new Error('Expected an output directory for synthetic fixtures.');
mkdirSync(output, { recursive: true });
const work = mkdtempSync(path.join(tmpdir(), 'SYN-historical-source-'));
const versions = [
  [17, 'b8b4969f4dced7b1a7a644e711e7f69749c93012'],
  [18, 'd2a67e5bf724d0354117ecb916e6d2352f65dde4'],
  [19, 'ef3cff61d733f0d1f394e77b79d8cf0cea4b2ed4'],
];
function run(command, args, options = {}) {
  const result = spawnSync(command, args, { cwd: repo, stdio: 'inherit', ...options });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} failed with exit status ${result.status}`);
  return result;
}
try {
  for (const [version, commit] of versions) {
    const target = path.join(output, `synthetic-v${version}.db`);
    if (existsSync(target)) throw new Error(`Refusing to overwrite fixture ${target}`);
    const source = path.join(work, `v${version}`);
    mkdirSync(source);
    // Commit IDs are fixed above, not user-controlled. Archive never changes branches.
    const archive = spawnSync('git', ['archive', '--format=tar', commit], {
      cwd: repo, maxBuffer: 100 * 1024 * 1024,
    });
    if (archive.error) throw archive.error;
    if (archive.status !== 0) throw new Error(`git archive failed for v${version}`);
    run('tar', ['-xf', '-', '-C', source], { input: archive.stdout, stdio: ['pipe', 'inherit', 'inherit'] });
    const generator = path.join(source, 'SyntheticHistoricalFixture');
    mkdirSync(generator);
    writeFileSync(path.join(generator, 'SyntheticHistoricalFixture.csproj'), `
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><ProjectReference Include="../src/NotaryPro.Infrastructure/NotaryPro.Infrastructure.csproj" /></ItemGroup>
</Project>\n`);
    writeFileSync(path.join(generator, 'Program.cs'), readFileSync(path.join(repo, 'tests/fixtures/HistoricalDatabaseGenerator.cs')));
    run(process.execPath, [path.join(repo, 'scripts/run-dotnet.mjs'), 'exec', 'run',
      '--project', path.join(generator, 'SyntheticHistoricalFixture.csproj'), '-c', 'Release', '--',
      path.join(source, 'synthetic-live.db'), target, String(version)]);
  }
} finally {
  rmSync(work, { recursive: true, force: true });
}
