import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const code = await readFile(new URL('../../Components/Pages/IpAnalysis.razor.cs', import.meta.url), 'utf8');

test('IP lookup waits stop and batch lookups do not continue after page disposal', () => {
  assert.match(code, /private readonly CancellationTokenSource _pageLifetimeCts/);
  assert.match(code, /IpService\.GetIpInfoAsync\(input, cancellationToken\)/);
  assert.match(code, /IpService\.GetIpInfoAsync\(ip, cancellationToken\)/);
  assert.match(code, /public async ValueTask DisposeAsync\(\)[\s\S]*?_pageLifetimeCts\.Cancel\(\)/);
  assert.equal((code.match(/catch \(OperationCanceledException\) when \(cancellationToken\.IsCancellationRequested\)/g) ?? []).length, 2);
});
