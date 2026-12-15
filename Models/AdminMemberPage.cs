namespace Monitoring.Blazor.Models;

public sealed record AdminMemberPage(
    IReadOnlyList<AdminMemberSummary> Members,
    int TotalCount,
    int CurrentPage,
    int PageSize);
