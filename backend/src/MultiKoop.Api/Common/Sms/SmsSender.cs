using MultiKoop.Api.Common.Security;
using MultiKoop.Api.Modules.Auth.Domain;

namespace MultiKoop.Api.Common.Sms;

/// <param name="PhoneE164">+905XXXXXXXXX</param>
public sealed record SmsMessage(string PhoneE164, string Text, SmsKind Kind);

/// <summary>SMS gönderimi bir arayüz arkasındadır. Gerçek sağlayıcı (Netgsm/İletiMerkezi) Faz 9'da eklenir. Hata fırlatabilir.</summary>
public interface ISmsSender
{
    Task SendAsync(SmsMessage message, CancellationToken ct);
}

/// <summary>
/// Geliştirme/test için sahte gönderici: gerçek SMS atmaz. İçerik (OTP kodu dahil) YALNIZCA Development ortamında loga yazılır;
/// diğer ortamlarda yalnızca "gönderildi" bilgisi yazılır (kod, telefon ve metin asla).
/// </summary>
public sealed class ConsoleSmsSender(ILogger<ConsoleSmsSender> logger, IHostEnvironment env) : ISmsSender
{
    public Task SendAsync(SmsMessage message, CancellationToken ct)
    {
        if (env.IsDevelopment())
            logger.LogInformation("SAHTE SMS [{Kind}] -> {Phone}: {Text}", message.Kind, PhoneNumber.Mask(message.PhoneE164), message.Text);
        else
            logger.LogInformation("Sahte SMS gönderildi [{Kind}] (içerik gizli)", message.Kind);
        return Task.CompletedTask;
    }
}
