using System.Reflection;
using Microsoft.JSInterop;
using Monitoring.Blazor.Components.Pages;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AdminUsersConfirmationTests
{
    [Fact]
    public async Task ConfirmAsync_ReturnsFalseWhenBrowserConfirmationFails()
    {
        var component = new AdminUsers();
        typeof(AdminUsers).GetProperty("JSRuntime", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(component, new FailingJsRuntime());
        var method = typeof(AdminUsers).GetMethod("ConfirmAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var invocation = Assert.IsAssignableFrom<Task<bool>>(method.Invoke(component, ["confirm change"]));

        var confirmed = await invocation;

        Assert.False(confirmed);
    }

    private sealed class FailingJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            ValueTask.FromException<TValue>(new InvalidOperationException("Browser is disconnected."));

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromException<TValue>(new InvalidOperationException("Browser is disconnected."));
    }
}
