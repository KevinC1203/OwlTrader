namespace QuantTrading.Risk.Alerts;

using System.Net;
using System.Net.Mail;

public sealed class SmtpEmailAlertNotifier : IAlertNotifier
{
    private readonly string? _host;
    private readonly int _port;
    private readonly bool _enableSsl;
    private readonly string? _user;
    private readonly string? _password;
    private readonly string? _from;
    private readonly string? _to;

    public SmtpEmailAlertNotifier(
        string? host,
        int port,
        bool enableSsl,
        string? user,
        string? password,
        string? from,
        string? to)
    {
        _host = string.IsNullOrWhiteSpace(host) ? null : host.Trim();
        _port = port;
        _enableSsl = enableSsl;
        _user = string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        _password = string.IsNullOrWhiteSpace(password) ? null : password;
        _from = string.IsNullOrWhiteSpace(from) ? null : from.Trim();
        _to = string.IsNullOrWhiteSpace(to) ? null : to.Trim();
    }

    public string Channel => "email";

    public bool IsConfigured => _host is not null && _from is not null && _to is not null;

    public Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return Task.CompletedTask;
        }

        using var client = new SmtpClient(_host!, _port)
        {
            EnableSsl = _enableSsl,
            Credentials = _user is null ? null : new NetworkCredential(_user, _password),
        };
        using var mail = new MailMessage(_from!, _to!)
        {
            Subject = $"[{message.Severity}] {message.Title}",
            Body = message.Body,
        };
        return client.SendMailAsync(mail, cancellationToken);
    }
}