using MultiKoop.Api.Modules.System.Features.GetHealth;

namespace MultiKoop.Api.Modules.System;

// Her modül: Add<Modül>Module (servisler) + Map<Modül>Endpoints (uç noktalar). Program.cs'e birer satır eklenir.
public static class SystemModule
{
    public static IServiceCollection AddSystemModule(this IServiceCollection services) => services;

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        GetHealthEndpoint.Map(app);
        return app;
    }
}
