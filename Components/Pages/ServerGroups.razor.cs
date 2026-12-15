using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class ServerGroups
{
    private readonly List<RowModel> _rows = [];
    private string? _message;
    private bool _isError;
    private int _currentPage = 1;
    private int CurrentPage => DashboardHostPagination.NormalizePage(_currentPage, _rows.Count);
    private int PageCount => DashboardHostPagination.GetPageCount(_rows.Count);
    private int FirstVisibleRow => _rows.Count == 0 ? 0 : ((CurrentPage - 1) * DashboardHostPagination.PageSize) + 1;
    private int LastVisibleRow => Math.Min(CurrentPage * DashboardHostPagination.PageSize, _rows.Count);
    private IReadOnlyList<RowModel> PageRows => DashboardHostPagination.GetPage(_rows, CurrentPage);

    protected override void OnInitialized()
    {
        Reload();
    }

    private void Reload()
    {
        _rows.Clear();
        var hosts = MonitorState.GetSnapshot(TimeSpan.FromSeconds(15));
        var catalog = ServerCatalogRepository.LoadSnapshot();

        foreach (var host in hosts)
        {
            catalog.TryGetValue(host.Info.Hostname, out var metadata);
            _rows.Add(new RowModel
            {
                Hostname = host.Info.Hostname,
                Ip = host.Info.Ip,
                IsOnline = host.IsOnline,
                Group = metadata?.Group ?? string.Empty,
                Tags = metadata?.Tags ?? string.Empty
            });
        }
    }

    private Task ReloadAsync()
    {
        Reload();
        _message = Language.T("서버 그룹 정보를 새로 불러왔습니다.", "Server group data refreshed.");
        _isError = false;
        return InvokeAsync(StateHasChanged);
    }

    private void SetPage(int page) =>
        _currentPage = DashboardHostPagination.NormalizePage(page, _rows.Count);

    private async Task SaveAsync(RowModel row)
    {
        if (row.Group?.Length > ServerMetadataLimits.GroupLength || row.Tags?.Length > ServerMetadataLimits.TagsLength)
        {
            _message = Language.T(
                $"그룹명은 {ServerMetadataLimits.GroupLength}자, 태그는 {ServerMetadataLimits.TagsLength}자까지 입력할 수 있습니다.",
                $"Group names allow up to {ServerMetadataLimits.GroupLength} characters and tags up to {ServerMetadataLimits.TagsLength}.");
            _isError = true;
            await InvokeAsync(StateHasChanged);
            return;
        }

        try
        {
            ServerCatalogRepository.Save(row.Hostname, new ServerMetadata
            {
                Group = row.Group?.Trim() ?? string.Empty,
                Tags = row.Tags?.Trim() ?? string.Empty
            });
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Server catalog save failed ({ErrorType}).", exception.GetType().Name);
            _message = ServerCatalogFeedback.SaveFailed(Language);
            _isError = true;
            await InvokeAsync(StateHasChanged);
            return;
        }

        _message = Language.T($"{row.Hostname} 서버 정보를 저장했습니다.", $"Saved metadata for {row.Hostname}.");
        _isError = false;
        await JS.InvokeVoidAsync("monitorSettings.showToast", _message, "success");
        await InvokeAsync(StateHasChanged);
    }

    private sealed class RowModel
    {
        public string Hostname { get; set; } = string.Empty;
        public string Ip { get; set; } = string.Empty;
        public bool IsOnline { get; set; }
        public string Group { get; set; } = string.Empty;
        public string Tags { get; set; } = string.Empty;
    }
}
