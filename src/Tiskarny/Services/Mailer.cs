using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Text;
using Tiskarny.Data;
using Tiskarny.Models;

namespace Tiskarny.Services;

public sealed class Mailer
{
    public async Task<(bool Ok, string Detail)> SendAsync(
        IReadOnlyList<RaisedAlert> alerts,
        SettingsStore settings,
        CancellationToken ct,
        bool ignoreSendWindow = false)
    {
        var filtered = MailPolicy.FilterForMail(alerts, settings);
        var composed = EmailText.Compose(filtered, settings.Get(SettingKeys.PublicUrl));
        if (composed is null)
            return (true, "");

        if (!ignoreSendWindow && !MailPolicy.IsWithinSendWindow(settings))
            return (true, "Mimo povolený čas odesílání — e-mail se neodeslal.");

        var host = settings.Get(SettingKeys.SmtpHost);
        var from = settings.Get(SettingKeys.SmtpFrom);
        var to = settings.Get(SettingKeys.SmtpTo);
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            return (false, "Vyplňte SMTP server, odesílatele a příjemce.");

        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(from.Trim()));
            foreach (var recipient in to.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = composed.Value.Subject;
            message.Body = new TextPart(TextFormat.Plain) { Text = composed.Value.Body };

            using var client = new SmtpClient { Timeout = 15000 };
            await client.ConnectAsync(host.Trim(), settings.GetInt(SettingKeys.SmtpPort, 587), Security(settings.Get(SettingKeys.SmtpSecurity, "auto")), ct);
            var user = settings.Get(SettingKeys.SmtpUser);
            if (!string.IsNullOrEmpty(user))
                await client.AuthenticateAsync(user, settings.Get(SettingKeys.SmtpPassword), ct);
            await client.SendAsync(new SmtpSendRequest(message), ct);
            await client.DisconnectAsync(true, ct);
            return (true, "Zkušební e-mail byl odeslán.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string Detail)> SendReportAsync(
        string recipients,
        string subject,
        string plainBody,
        string htmlBody,
        SettingsStore settings,
        CancellationToken ct)
    {
        var host = settings.Get(SettingKeys.SmtpHost);
        var from = settings.Get(SettingKeys.SmtpFrom);
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            return (false, "Vyplňte SMTP server a odesílatele v Nastavení.");

        var list = ParseRecipients(recipients);
        if (list.Count == 0)
            return (false, "Zadejte alespoň jednoho příjemce.");

        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(from.Trim()));
            foreach (var recipient in list)
                message.To.Add(MailboxAddress.Parse(recipient));
            message.Subject = subject;
            var builder = new BodyBuilder
            {
                TextBody = plainBody,
                HtmlBody = htmlBody
            };
            message.Body = builder.ToMessageBody();

            using var client = new SmtpClient { Timeout = 15000 };
            await client.ConnectAsync(host.Trim(), settings.GetInt(SettingKeys.SmtpPort, 587), Security(settings.Get(SettingKeys.SmtpSecurity, "auto")), ct);
            var user = settings.Get(SettingKeys.SmtpUser);
            if (!string.IsNullOrEmpty(user))
                await client.AuthenticateAsync(user, settings.Get(SettingKeys.SmtpPassword), ct);
            await client.SendAsync(new SmtpSendRequest(message), ct);
            await client.DisconnectAsync(true, ct);
            return (true, "Report byl odeslán na " + string.Join(", ", list) + ".");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, ex.Message);
        }
    }

    public static List<string> ParseRecipients(string? raw) =>
        (raw ?? "")
            .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Contains('@', StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static SecureSocketOptions Security(string value) => value switch
    {
        "none" => SecureSocketOptions.None,
        "starttls" => SecureSocketOptions.StartTls,
        "ssl" => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.Auto
    };
}
