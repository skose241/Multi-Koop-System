# Multi-Koop Backend

ASP.NET Core Web API (.NET 10), modüler monolit. Kendi CQRS altyapımız (MediatR yok), EF Core + PostgreSQL.

## Çalıştırma

Önkoşul: .NET SDK 10, PostgreSQL (geliştirme değeri `appsettings.Development.json` içindedir: `localhost:5434`, veritabanı `multikoop`).

```bash
cd backend
dotnet run --project src/MultiKoop.Api --launch-profile http   # http://localhost:5080
curl http://localhost:5080/api/health
```

Development'ta açılışta bekleyen migration'lar otomatik uygulanır; Production'da uygulanmaz: migration dağıtım adımında elle uygulanır (`dotnet ef database update --project src/MultiKoop.Api` veya `dotnet ef migrations script --idempotent` ile üretilen SQL script). Production'da `ConnectionStrings__Default` boşsa uygulama açılışta hata vererek durur. CORS yalnızca Development'ta açıktır (web ve API aynı alan adında, Caddy arkasında). `/openapi/v1.json` yalnızca Development'ta sunulur. Production'da bağlantı metni ortam değişkeniyle verilir: `ConnectionStrings__Default`.

## OpenAPI

Tanım her build'de (`Microsoft.Extensions.ApiDescription.Server` ile, uygulama başlatılarak) `backend/openapi/multikoop.json` dosyasına üretilir ve git'e girer. Hata yanıtları `ApiProblem` şemasıyla (kodlar `ApiErrorCodes` sabitlerinden) tüm uçlara eklenir. Web (Orval) bu dosyadan kod üretir. API'yi değiştirdiyseniz build alıp dosyadaki farkı commit edin.

## Testler

```bash
dotnet test                       # birim testleri; entegrasyon testleri ATLANIR
MULTIKOOP_TEST_DB="Host=localhost;Port=5434;Database=multikoop_test;Username=multikoop;Password=multikoop_dev" dotnet test
```

Entegrasyon testleri gerçek PostgreSQL ister (InMemory kullanılmaz); `MULTIKOOP_TEST_DB` yoksa atlanır. Test veritabanı (`multikoop_test`) önceden oluşturulmuş olmalıdır.

## Migration ekleme

```bash
dotnet ef migrations add <Ad> --project src/MultiKoop.Api -o Common/Persistence/Migrations
```

(`dotnet-ef` aracı gerekir: `dotnet tool install -g dotnet-ef`.)

## Yapı

```
src/MultiKoop.Api/
  Common/Cqrs/          ICommand/IQuery, handler arayüzleri, Dispatcher, decorator'lar
  Common/Errors/        ApiErrorCodes, ProblemDetails eşlemesi
  Common/Persistence/   AppDbContext, model kuralları (decimal numeric(18,2); float/double yasak)
  Modules/<Modül>/      <Modül>Module.cs + Features/<İşlem>/ (komut/sorgu, handler, validator, endpoint)
```

Decorator sırası (dıştan içe): Loglama -> Yetki -> Doğrulama -> Audit (yalnızca komut) -> Handler. Yetki ve Audit şimdilik geçişlidir (Faz 1'de doldurulacak). Ayrıntı `CqrsServiceCollectionExtensions` içindeki yorumdadır. Loglar istek değerlerini içermez (KVKK).

## Yeni feature ekleme

`Modules/<Modül>/Features/<İşlem>/` altına tek dosyada ya da ayrı dosyalarda: komut/sorgu kaydı (`ICommand<T>`/`IQuery<T>`), handler (`ICommandHandler<,>`/`IQueryHandler<,>`), isteğe bağlı `AbstractValidator<T>` ve endpoint. Handler ve validator'lar otomatik kaydedilir; endpoint'i modülün `Map<Modül>Endpoints` metoduna ekleyin. Uç noktalardan `IDispatcher` üzerinden çağırın. İş kuralı hatası için `ApiException(ApiErrorCodes.X, "Türkçe mesaj", status)` fırlatın.

## Yeni modül ekleme

1. `Modules/<Modül>/<Modül>Module.cs`: `Add<Modül>Module(IServiceCollection)` ve `Map<Modül>Endpoints(IEndpointRouteBuilder)`.
2. `Program.cs`'e iki satır: `builder.Services.Add<Modül>Module();` ve `app.Map<Modül>Endpoints();`.
3. Varlık yapılandırmaları (`IEntityTypeConfiguration<>`) assembly'den otomatik yüklenir; sonra migration ekleyin.
