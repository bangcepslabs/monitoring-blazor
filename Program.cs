using Monitoring.Blazor.Components;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Routing;
using System.Globalization;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = ApiRequestBodyLimits.DefaultMaxBytes);
builder.Services.Configure<IISServerOptions>(options =>
    options.MaxRequestBodySize = ApiRequestBodyLimits.DefaultMaxBytes);

var cookieSecurePolicy = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Configuration.AddJsonFile("appsettings.local.json", optional: true, reloadOnChange: true);
builder.Configuration.AddJsonFile("appsettings.private.json", optional: true, reloadOnChange: true);
builder.Configuration.AddEnvironmentVariables();
builder.Services.AddOpsEyeDataProtection(builder.Configuration, builder.Environment.ApplicationName);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    ForwardedHeadersSetup.Configure(options, builder.Configuration));
builder.Services.AddMemoryCache();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.Name = ".OpsEye.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = cookieSecurePolicy;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromHours(8);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        IpRateLimitBucket.GetBucket(httpContext.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("two-factor", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        IpRateLimitBucket.GetBucket(httpContext.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("ingest", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        IpRateLimitBucket.GetBucket(httpContext.Connection.RemoteIpAddress),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 120,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.AddPolicy("ollama", _ => RateLimitPartition.GetConcurrencyLimiter(
        "ollama",
        _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = 2,
            QueueLimit = 4,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = ".OpsEye.Auth";
        options.LoginPath = "/login";
        options.LogoutPath = "/auth/logout";
        options.AccessDeniedPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = cookieSecurePolicy;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                var sessionId = context.Principal?.FindFirstValue("sid");
                var memberIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (string.IsNullOrWhiteSpace(sessionId) || !long.TryParse(memberIdValue, out var memberId))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                var validator = context.HttpContext.RequestServices.GetRequiredService<MemberSessionValidator>();
                if (!await validator.IsValidAsync(sessionId, memberId, context.HttpContext.RequestAborted))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }
            }
        };
    });
builder.Services.AddHttpClient(nameof(SystemInfoCollector), client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddSingleton<BoundedIpApiResultCache>();
builder.Services.AddHttpClient<IpApiService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient(nameof(OllamaClient), client =>
{
    client.Timeout = TimeSpan.FromMinutes(5);
});
builder.Services.AddSingleton<SystemInfoCollector>();
builder.Services.AddSingleton<AlertEvaluator>();
builder.Services.AddSingleton<AlertDispatcher>();
builder.Services.AddSingleton<AlertNotificationSender>();
builder.Services.AddSingleton<IAlertNotificationSender>(services => services.GetRequiredService<AlertNotificationSender>());
builder.Services.AddSingleton<AlertPersistenceService>();
builder.Services.AddSingleton<AlertNotificationOutboxProcessor>();
builder.Services.AddSingleton<AlertSuppressor>();
builder.Services.AddSingleton<AlertSettingsRepository>();
builder.Services.AddSingleton<SecuritySettingsRepository>();
builder.Services.AddSingleton<EmailSettingsRepository>();
builder.Services.AddSingleton<NotificationSettingsRepository>();
builder.Services.AddScoped<LanguageState>();
builder.Services.AddSingleton<RuntimeSettingsRepository>();
builder.Services.AddSingleton<SqlTargetSettingsRepository>();
builder.Services.AddSingleton<ServerCatalogRepository>();
builder.Services.AddSingleton<SettingsBackupService>();
builder.Services.AddSingleton<EventTimelineService>();
builder.Services.AddSingleton<DependencyStatusService>();
builder.Services.AddSingleton<JavaLogParserService>();
builder.Services.AddSingleton<IisLogWorkspaceStore>();
builder.Services.AddSingleton<IisLogPreviewService>();
builder.Services.AddSingleton<OllamaClient>();
builder.Services.AddSingleton<OllamaAnalysisStore>();
builder.Services.AddSingleton<OllamaAnalysisQueue>();
builder.Services.AddSingleton<LogAutoExportService>();
builder.Services.AddSingleton<LogAutoImportService>();
builder.Services.AddSingleton<MonitoringSnapshotQueue>();
builder.Services.AddSingleton<MonitoringHealthState>();
builder.Services.AddSingleton<DatabaseInitializationHealthState>();
builder.Services.AddSingleton(new DatabaseInitializationRetryOptions(TimeSpan.FromSeconds(10)));
builder.Services.AddSingleton<IDatabaseInitializationRunner, DatabaseInitializationRunner>();
builder.Services.AddSingleton<ApiMetricsState>();
builder.Services.AddSingleton<MonitorStateService>();
builder.Services.AddSingleton<AuditLogService>();
builder.Services.AddSingleton<SqlTargetSettingsService>();
builder.Services.AddSingleton<SlowQueryService>();
builder.Services.AddSingleton<EmailSenderService>();
builder.Services.AddSingleton<IPasswordResetEmailSender>(serviceProvider => serviceProvider.GetRequiredService<EmailSenderService>());
builder.Services.AddSingleton<PasswordResetEmailOutboxService>();
builder.Services.AddSingleton<PasswordResetEmailOutboxProcessor>();
builder.Services.AddSingleton<SettingsBackupArchiveService>();
builder.Services.AddScoped<DataHealthCleanupService>();
builder.Services.AddSingleton<IPasswordHasher<MemberEntity>, PasswordHasher<MemberEntity>>();
builder.Services.AddScoped<MemberAuthService>();
builder.Services.AddScoped<MemberAdministrationService>();
builder.Services.AddScoped<MemberDirectoryService>();
builder.Services.AddScoped<MemberAccountRecoveryService>();
builder.Services.AddScoped<MemberSessionService>();
builder.Services.AddScoped<MemberTwoFactorService>();
builder.Services.AddScoped<MemberSessionValidator>();
builder.Services.AddScoped<MemberAuditLogQueryService>();
builder.Services.AddDbContextFactory<MonitoringDbContext>(options =>
{
    var connString = builder.Configuration.GetConnectionString("MonitoringDb");
    if (string.IsNullOrWhiteSpace(connString))
    {
        throw new InvalidOperationException("ConnectionStrings:MonitoringDb is required for MSSQL.");
    }

    options.UseSqlServer(connString);
});
builder.Services.AddHostedService<ServerMonitorWorker>();
builder.Services.AddHostedService<DatabaseInitializationRecoveryWorker>();
builder.Services.AddHostedService<MonitoringSnapshotWorker>();
builder.Services.AddHostedService<AlertWorker>();
builder.Services.AddHostedService<AlertNotificationOutboxWorker>();
builder.Services.AddHostedService<AgentConnectivityWorker>();
builder.Services.AddHostedService<ApiMetricsPersistenceWorker>();
builder.Services.AddHostedService<DataRetentionWorker>();
builder.Services.AddHostedService<LogAutoExportWorker>();
builder.Services.AddHostedService<LogAutoImportWorker>();
builder.Services.AddHostedService<SettingsBackupWorker>();
builder.Services.AddHostedService<IisLogWorkspaceCleanupWorker>();
builder.Services.AddHostedService<PasswordResetEmailOutboxWorker>();
builder.Services.AddHostedService<OllamaAnalysisWorker>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    if (!ConfigurationSecretSourceAudit.IsDataDirectoryConfigured(app.Configuration))
    {
        app.Logger.LogWarning(
            "Monitoring:DataDirectory is not configured. Runtime data and Data Protection keys will use the application directory; configure a persistent data volume to preserve them across deployments.");
    }

    var jsonBackedSecretKeys = ConfigurationSecretSourceAudit.FindJsonBackedSecretKeys(app.Configuration);
    if (jsonBackedSecretKeys.Count > 0)
    {
        app.Logger.LogWarning(
            "Sensitive configuration keys are supplied by JSON configuration providers: {ConfigurationKeys}. Use environment variables or a platform secret store for production secrets.",
            string.Join(", ", jsonBackedSecretKeys));
    }
}



var databaseInitializationHealth = app.Services.GetRequiredService<DatabaseInitializationHealthState>();
var databaseInitializationRunner = app.Services.GetRequiredService<IDatabaseInitializationRunner>();
try
{
    await databaseInitializationRunner.InitializeAsync(CancellationToken.None);
    databaseInitializationHealth.MarkSucceeded();
}
catch (Exception exception)
{
    databaseInitializationHealth.MarkFailed(exception);
    var errorType = exception.GetType().Name;
    var sqlErrorNumber = SqlErrorDiagnostics.FindErrorNumber(exception);
    try
    {
        app.Logger.LogWarning(
            "Database initialization failed ({ErrorType}, SQL error {SqlErrorNumber}). The application will continue without database access.",
            errorType,
            sqlErrorNumber);
    }
    catch
    {
        Console.Error.WriteLine(
            $"Database initialization failed ({errorType}, SQL error {sqlErrorNumber}). The application will continue without database access.");
    }
}

// Configure the HTTP request pipeline.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<DatabaseInitializationGateMiddleware>();

app.MapMonitoringHealthEndpoints();

app.MapAuthenticationEndpoints();

app.UseStatusCodePagesWithReExecute("/not-found");
var useHttpsRedirection = app.Configuration.GetValue("Monitoring:UseHttpsRedirection", true);
if (useHttpsRedirection)
{
    app.UseHttpsRedirection();
}
app.UseSession();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    var acceptsHtml = context.Request.GetTypedHeaders().Accept?
        .Any(value => string.Equals(value.MediaType.Value, "text/html", StringComparison.OrdinalIgnoreCase)) == true;
    if (context.User.Identity?.IsAuthenticated == true &&
        (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) &&
        acceptsHtml)
    {
        context.Response.Headers.CacheControl = "no-store, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
    }

    await next();
});
app.UseMiddleware<SameOriginWriteProtectionMiddleware>();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/api"))
    {
        await next();
        return;
    }

    var stopwatch = Stopwatch.StartNew();
    var metricPath = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "/api/_unmatched";
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["Server-Timing"] = $"app;dur={stopwatch.Elapsed.TotalMilliseconds:0.0}";
        return Task.CompletedTask;
    });
    try
    {
        await next();
    }
    finally
    {
        stopwatch.Stop();
        var elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
        var statusCode = context.Response.StatusCode;
        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            app.Logger.LogError(
                "API request {Method} {Path} completed with {StatusCode} in {ElapsedMs} ms. TraceId={TraceId}",
                context.Request.Method,
                metricPath,
                statusCode,
                elapsedMs,
                context.TraceIdentifier);
        }
        else
        {
            app.Logger.LogDebug(
                "API request {Method} {Path} completed with {StatusCode} in {ElapsedMs} ms. TraceId={TraceId}",
                context.Request.Method,
                metricPath,
                statusCode,
                elapsedMs,
                context.TraceIdentifier);
        }

        context.RequestServices.GetRequiredService<ApiMetricsState>().Record(metricPath, statusCode, elapsedMs);
    }
});
app.Use(async (context, next) =>
{
    var path = context.Request.Path;

    if (ApiAccessPolicy.IsPublicIngest(path))
    {
        var configuredAgentKey = app.Configuration["Monitoring:Ingest:ApiKey"];
        var suppliedAgentKey = context.Request.Headers["X-OpsEye-Agent-Key"].ToString();
        if (!AgentKeyValidator.IsValid(configuredAgentKey, suppliedAgentKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Valid agent key required.");
            return;
        }
    }

    if (ApiAccessPolicy.RequiresAdmin(path) && context.User.IsInRole("Admin") != true)
    {
        context.Response.StatusCode = context.User.Identity?.IsAuthenticated == true
            ? StatusCodes.Status403Forbidden
            : StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsync(context.User.Identity?.IsAuthenticated == true
            ? "Administrator role required."
            : "Authentication required.");
        return;
    }

    if (context.Request.Path.StartsWithSegments("/api") &&
        !ApiAccessPolicy.IsPublicIngest(path) &&
        context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsync("Authentication required.");
        return;
    }

    var acceptsHtml = context.Request.GetTypedHeaders().Accept?
        .Any(value => string.Equals(value.MediaType.Value, "text/html", StringComparison.OrdinalIgnoreCase)) == true;

    if (context.User.Identity?.IsAuthenticated != true &&
        HttpMethods.IsGet(context.Request.Method) &&
        acceptsHtml &&
        !path.StartsWithSegments("/login") &&
        !path.StartsWithSegments("/register") &&
        !path.StartsWithSegments("/api") &&
        !path.StartsWithSegments("/auth"))
    {
        var returnUrl = $"{context.Request.PathBase}{path}{context.Request.QueryString}";
        context.Response.Redirect($"/login?returnUrl={Uri.EscapeDataString(returnUrl)}");
        return;
    }

    await next();
});
app.UseAuthorization();

app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
app.MapAdminMonitoringEndpoints();
app.MapMonitoringAgentEndpoints();

app.MapLogEndpoints();

app.MapOllamaAnalysisEndpoints();

app.MapAlertEndpoints();

app.MapSettingsBackupEndpoints();

app.MapOperationalStatusEndpoints();

app.MapDashboardReportEndpoints();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
