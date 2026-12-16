using System.Text.Json;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private string _sqlHostSearch = string.Empty;
    private string SqlHostSearch
    {
        get => _sqlHostSearch;
        set => _sqlHostSearch = LimitHostSearch(value);
    }
    private int _sqlHostPage = 1;

    private int CountSqlFilteredHosts()
    {
        var search = SqlHostSearch.Trim();
        return string.IsNullOrEmpty(search)
            ? _orderedHosts.Count
            : _orderedHosts.Count(host => MatchesSqlHostSearch(host, search));
    }

    private (List<HostState> Items, int TotalCount, int CurrentPage) GetSqlFilteredHostPage(int page)
    {
        var search = SqlHostSearch.Trim();
        return DashboardHostPagination.GetFilteredPage(
            _orderedHosts,
            page,
            host => string.IsNullOrEmpty(search) || MatchesSqlHostSearch(host, search));
    }

    private void ResetSqlHostPage() => _sqlHostPage = 1;

    private void SetSqlHostPage(int page)
    {
        var filteredHostCount = CountSqlFilteredHosts();
        _sqlHostPage = DashboardHostPagination.NormalizePage(page, filteredHostCount);
    }

    private static bool MatchesSqlHostSearch(HostState host, string search) =>
        host.Info.Hostname.Contains(search, StringComparison.OrdinalIgnoreCase)
        || host.Info.Ip.Contains(search, StringComparison.OrdinalIgnoreCase);

    private Task LoadSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = Language.T("먼저 호스트를 선택하세요.", "Select a host first.");
            return Task.CompletedTask;
        }

        SqlTargetSettings = SqlTargetSettingsService.GetSettings(SelectedHost.Info.Hostname);
        SqlTargetStatusMessage = Language.T($"{SelectedHost.Info.Hostname}의 SQL 접근 설정을 불러왔습니다.", $"Loaded SQL access for {SelectedHost.Info.Hostname}.");
        return InvokeAsync(StateHasChanged);
    }

    private async Task SaveSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = Language.T("먼저 호스트를 선택하세요.", "Select a host first.");
            return;
        }

        if (string.IsNullOrWhiteSpace(SqlTargetSettings.Server))
        {
            SqlTargetStatusMessage = Language.T("SQL Server 호스트를 입력하세요.", "SQL Server host is required.");
            return;
        }

        IsSavingSqlTarget = true;
        try
        {
            try
            {
                await SqlTargetSettingsService.SaveAsync(SelectedHost.Info.Hostname, SqlTargetSettings);
            }
            catch (Exception exception)
            {
                Logger.LogWarning("SQL access settings save failed ({ErrorType}).", exception.GetType().Name);
                SqlTargetStatusMessage = Language.T("SQL 접근 설정을 저장하지 못했습니다.", "SQL access settings could not be saved.");
                await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("SQL 접근 설정 저장에 실패했습니다.", "SQL access settings could not be saved."), "danger");
                return;
            }

            SqlTargetStatusMessage = Language.T($"{SelectedHost.Info.Hostname}의 SQL 접근 설정을 저장했습니다.", $"Saved SQL access for {SelectedHost.Info.Hostname}.");
            try
            {
                await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("SQL 접근 설정을 저장했습니다.", "SQL access settings saved."), "success");
            }
            catch (JSException)
            {
                // The settings are already persisted; the browser toast is supplementary feedback.
            }
        }
        finally
        {
            IsSavingSqlTarget = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ResetSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = Language.T("먼저 호스트를 선택하세요.", "Select a host first.");
            return;
        }

        await SqlTargetSettingsService.RemoveAsync(SelectedHost.Info.Hostname);
        SqlTargetSettings = SqlTargetSettingsService.GetSettings(SelectedHost.Info.Hostname);
        SqlTargetStatusMessage = Language.T(
            $"{SelectedHost.Info.Hostname}의 SQL 접근 설정을 기본값으로 초기화했습니다.",
            $"Reset SQL access for {SelectedHost.Info.Hostname} to the default configuration.");
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadSlowQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        var hostname = SelectedHost.Info.Hostname;
        var requestVersion = Interlocked.Increment(ref _slowQueryRequestVersion);
        AbortBrowserRequest(_slowQueryRequestId);
        var requestId = _slowQueryRequestId = Guid.NewGuid().ToString("N");
        IsLoadingSlowQueries = true;
        SlowQueryError = null;
        try
        {
            var result = await FetchListAsync<SlowQueryRow>($"api/sql/slow-queries?hostname={Uri.EscapeDataString(hostname)}", requestId);
            if (requestVersion != Interlocked.Read(ref _slowQueryRequestVersion) || !IsSelectedSqlHost(hostname))
            {
                return;
            }

            if (result.Error is not null)
            {
                SlowQueryError = result.Error;
                SlowQueries = [];
            }
            else
            {
                SlowQueries = result.Data ?? [];
            }
        }
        finally
        {
            if (requestVersion == Interlocked.Read(ref _slowQueryRequestVersion))
            {
                IsLoadingSlowQueries = false;
                _slowQueryRequestId = null;
                await RefreshSqlDiagnosticsUiAsync();
            }
        }
    }

    private async Task LoadBlockingQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        var hostname = SelectedHost.Info.Hostname;
        var requestVersion = Interlocked.Increment(ref _blockingQueryRequestVersion);
        AbortBrowserRequest(_blockingQueryRequestId);
        var requestId = _blockingQueryRequestId = Guid.NewGuid().ToString("N");
        IsLoadingBlockingQueries = true;
        BlockingQueryError = null;
        try
        {
            var result = await FetchListAsync<BlockingQueryRow>($"api/sql/blocking-queries?hostname={Uri.EscapeDataString(hostname)}", requestId);
            if (requestVersion != Interlocked.Read(ref _blockingQueryRequestVersion) || !IsSelectedSqlHost(hostname))
            {
                return;
            }

            if (result.Error is not null)
            {
                BlockingQueryError = result.Error;
                BlockingQueries = [];
            }
            else
            {
                BlockingQueries = result.Data ?? [];
            }
        }
        finally
        {
            if (requestVersion == Interlocked.Read(ref _blockingQueryRequestVersion))
            {
                IsLoadingBlockingQueries = false;
                _blockingQueryRequestId = null;
                await RefreshSqlDiagnosticsUiAsync();
            }
        }
    }

    private async Task LoadTopIoQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        var hostname = SelectedHost.Info.Hostname;
        var requestVersion = Interlocked.Increment(ref _topIoQueryRequestVersion);
        AbortBrowserRequest(_topIoQueryRequestId);
        var requestId = _topIoQueryRequestId = Guid.NewGuid().ToString("N");
        IsLoadingTopIoQueries = true;
        TopIoError = null;
        try
        {
            var result = await FetchListAsync<TopIoQueryRow>($"api/sql/top-io-queries?hostname={Uri.EscapeDataString(hostname)}", requestId);
            if (requestVersion != Interlocked.Read(ref _topIoQueryRequestVersion) || !IsSelectedSqlHost(hostname))
            {
                return;
            }

            if (result.Error is not null)
            {
                TopIoError = result.Error;
                TopIoQueries = [];
            }
            else
            {
                TopIoQueries = result.Data ?? [];
            }
        }
        finally
        {
            if (requestVersion == Interlocked.Read(ref _topIoQueryRequestVersion))
            {
                IsLoadingTopIoQueries = false;
                _topIoQueryRequestId = null;
                await RefreshSqlDiagnosticsUiAsync();
            }
        }
    }

    private async Task<(List<T>? Data, string? Error)> FetchListAsync<T>(string url, string? requestId = null)
    {
        try
        {
            var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.getJson", url, requestId);
            if (!response.Ok)
            {
                if (response.Status != 0)
                {
                    Logger.LogWarning("Dashboard data request returned HTTP {StatusCode}.", response.Status);
                }
                return (null, PageOperationFeedback.For(PageOperation.DashboardDataLoad, Language));
            }

            var data = string.IsNullOrWhiteSpace(response.Body)
                ? null
                : JsonSerializer.Deserialize<List<T>>(response.Body, JsonSerializerOptions.Web);
            return (data ?? [], null);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Dashboard data request failed ({ErrorType}).", ex.GetType().Name);
            return (null, PageOperationFeedback.For(PageOperation.DashboardDataLoad, Language));
        }
    }

    private sealed record BrowserApiResponse(bool Ok, int Status, string? Body);

    private void InvalidateSqlDiagnostics()
    {
        Interlocked.Increment(ref _slowQueryRequestVersion);
        Interlocked.Increment(ref _blockingQueryRequestVersion);
        Interlocked.Increment(ref _topIoQueryRequestVersion);
        AbortBrowserRequest(_slowQueryRequestId);
        AbortBrowserRequest(_blockingQueryRequestId);
        AbortBrowserRequest(_topIoQueryRequestId);
        _slowQueryRequestId = null;
        _blockingQueryRequestId = null;
        _topIoQueryRequestId = null;
        IsLoadingSlowQueries = false;
        IsLoadingBlockingQueries = false;
        IsLoadingTopIoQueries = false;
        SlowQueries = null;
        BlockingQueries = null;
        TopIoQueries = null;
        SlowQueryError = null;
        BlockingQueryError = null;
        TopIoError = null;
    }

    private void AbortBrowserRequest(string? requestId)
    {
        if (!string.IsNullOrWhiteSpace(requestId))
        {
            _ = AbortBrowserRequestAsync(requestId);
        }
    }

    private async Task AbortBrowserRequestAsync(string requestId)
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.abortRequest", requestId);
        }
        catch (JSException)
        {
            // Request cancellation is best-effort during page teardown.
        }
        catch (InvalidOperationException)
        {
            // JS interop may already be unavailable during page teardown.
        }
        catch (OperationCanceledException)
        {
            // Circuit shutdown can cancel the best-effort abort notification.
        }
    }

    private bool IsSelectedSqlHost(string hostname) =>
        string.Equals(SelectedHost?.Info.Hostname, hostname, StringComparison.OrdinalIgnoreCase);

    private async Task RefreshSqlDiagnosticsUiAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (InvalidOperationException)
        {
            // Component disposal can race a finishing browser request.
        }
    }

    private string SqlIntegratedSecurityChoice
    {
        get => SqlTargetSettings.IntegratedSecurity ? "Y" : "N";
        set => SqlTargetSettings.IntegratedSecurity = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string SqlEncryptChoice
    {
        get => SqlTargetSettings.Encrypt ? "Y" : "N";
        set => SqlTargetSettings.Encrypt = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string SqlTrustCertificateChoice
    {
        get => SqlTargetSettings.TrustServerCertificate ? "Y" : "N";
        set => SqlTargetSettings.TrustServerCertificate = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private async Task SelectSqlHost(string host)
    {
        SelectedSqlHost = host;
        SqlTargetSettings = SqlTargetSettingsService.GetSettings(host);
        SqlTargetStatusMessage = Language.T($"{host}의 SQL 접근 설정을 불러왔습니다.", $"Loaded SQL access for {host}.");
        ShowSqlAccessPanel = true;
        await InvokeAsync(StateHasChanged);
    }
}
