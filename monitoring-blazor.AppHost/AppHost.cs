var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("monitoring-blazor", "../Monitoring.Blazor.csproj");

builder.Build().Run();
