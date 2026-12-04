using System.Globalization;
using System.Reflection;
using FluentValidation;
using Scrutor;

namespace MultiKoop.Api.Common.Cqrs;

public static class CqrsServiceCollectionExtensions
{
    /// <summary>
    /// Handler ve validator'ları assembly taramasıyla kaydeder, decorator zincirini kurar.
    ///
    /// DECORATOR SIRASI (dıştan içe; Scrutor'da SON eklenen en DIŞTA çalışır):
    ///   istek -> Loglama -> Yetki -> Doğrulama -> Audit -> Handler
    /// Yetki doğrulamadan önce çalışır: yetkisiz istek doğrulama mesajı görmez ve audit'e girmez;
    /// geçersiz istek de audit'e girmez. Audit yalnızca komutlarda vardır.
    /// Aşağıdaki Decorate satırları İÇTEN DIŞA yazılır; yeni decorator eklerken bu sıraya uyun
    /// (sırayı CqrsTests zincir testi korur).
    /// </summary>
    public static IServiceCollection AddCqrs(this IServiceCollection services, params Assembly[] assemblies)
    {
        // FluentValidation mesajları Türkçe.
        ValidatorOptions.Global.LanguageManager.Culture = new CultureInfo("tr");

        services.AddScoped<IDispatcher, Dispatcher>();

        services.Scan(scan => scan
            .FromAssemblies(assemblies)
            .AddClasses(c => c.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false)
                .AsImplementedInterfaces(t => IsOpen(t, typeof(ICommandHandler<,>)))
                .WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false)
                .AsImplementedInterfaces(t => IsOpen(t, typeof(IQueryHandler<,>)))
                .WithScopedLifetime()
            .AddClasses(c => c.AssignableTo(typeof(IValidator<>)), publicOnly: false)
                .As(t => t.GetInterfaces().Where(i => IsOpen(i, typeof(IValidator<>))))
                .WithScopedLifetime());

        // Sıra önemli: önce içteki, sonra dıştaki.
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(AuditCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(ValidationCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(ValidationQueryHandlerDecorator<,>));
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(AuthorizationCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(AuthorizationQueryHandlerDecorator<,>));
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(LoggingCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(LoggingQueryHandlerDecorator<,>));

        return services;
    }

    private static bool IsOpen(Type type, Type openGeneric) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == openGeneric;
}
