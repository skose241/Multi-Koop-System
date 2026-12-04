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
    /// DECORATOR SIRASI (Scrutor: SON eklenen en DIŞTA çalışır):
    ///   istek -> Loglama -> Doğrulama -> [Faz 1: Yetki -> Audit] -> Handler
    /// Yeni decorator eklemek için: ilgili sınıfı yazıp aşağıdaki listede, DAHA İÇTE çalışmasını
    /// istediğiniz sıraya göre, "Doğrulama"dan sonra ve "Loglama"dan önce bir Decorate satırı ekleyin.
    /// Yetki doğrulamadan önce, audit ise yetkiden sonra çalışmalıdır (yetkisiz istek audit'e girmez).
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
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(ValidationCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(ValidationQueryHandlerDecorator<,>));
        // (Faz 1: yetki ve audit decorator'ları buraya, doğrulamadan sonra eklenecek.)
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(LoggingCommandHandlerDecorator<,>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(LoggingQueryHandlerDecorator<,>));

        return services;
    }

    private static bool IsOpen(Type type, Type openGeneric) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == openGeneric;
}
