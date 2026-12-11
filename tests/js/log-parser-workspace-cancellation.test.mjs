import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const filtering = await readFile(new URL('../../Components/Pages/LogParser.Filtering.cs', import.meta.url), 'utf8');

test('a newer workspace filter cancels stale summary and page queries', () => {
  const debouncedSearch = filtering.match(/private async Task ApplyWorkspaceFiltersAfterDebounceAsync[\s\S]*?private void CancelPendingWorkspaceFilterSearch/)?.[0];
  assert.ok(debouncedSearch, 'debounced workspace search exists');
  assert.match(debouncedSearch, /await RefreshWorkspacePageAsync\(cancellationToken\)/);

  const refresh = filtering.match(/private async Task RefreshWorkspacePageAsync[\s\S]*?private async Task LoadWorkspacePageOnlyAsync/)?.[0];
  assert.ok(refresh, 'workspace refresh exists');
  assert.match(refresh, /RefreshWorkspacePageAsync\(CancellationToken cancellationToken = default\)/);
  assert.match(refresh, /QueryWorkspacePageAsync\(WorkspaceId!, criteria, Sorts, CurrentPage, PageSize, cancellationToken\)/);
  assert.match(refresh, /catch \(OperationCanceledException\) when \(cancellationToken\.IsCancellationRequested\)/);
});
