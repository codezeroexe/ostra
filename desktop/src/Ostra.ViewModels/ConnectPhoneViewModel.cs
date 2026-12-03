using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Services;
using QRCoder;

namespace Ostra.ViewModels;

public sealed record DeviceRow(long Id, string Name, string LastSeen);

/// <summary>Set the sync password, show the pairing QR code, and see or remove the paired phone.</summary>
public sealed partial class ConnectPhoneViewModel : PageViewModel
{
    private readonly Books _books;

    public ConnectPhoneViewModel(Books books)
        : base("Connect a phone")
    {
        _books = books;
    }

    public IPhoneServer? Server { get; set; }

    public ObservableCollection<DeviceRow> Devices { get; } = new();

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordButtonText))]
    [NotifyCanExecuteChangedFor(nameof(NewCodeCommand))]
    private bool _hasPassword;

    [ObservableProperty]
    private bool _hasDevices;

    /// <summary>PNG of the QR code, or null when there is no live code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCode))]
    private byte[]? _qrPng;

    /// <summary>The text inside the QR code.</summary>
    public string Payload { get; private set; } = string.Empty;

    [ObservableProperty]
    private string _codeText = string.Empty;

    public bool HasCode => QrPng is not null;

    public string PasswordButtonText => HasPassword ? "Change password" : "Set password";

    public override void Refresh()
    {
        Status = string.Empty;
        StatusIsError = false;
        Password = string.Empty;
        HasPassword = _books.Phones.HasPassword;
        LoadDevices();
        if (HasPassword)
        {
            ShowNewCode();
        }
        else
        {
            QrPng = null;
            CodeText = "Set the sync password first.";
        }
    }

    /// <summary>Called every second while the page is open, for the countdown and to notice a phone pairing.</summary>
    public void Tick()
    {
        if (QrPng is null)
        {
            return;
        }

        if (_books.Phones.CurrentCode is { } code)
        {
            TimeSpan left = code.ExpiresUtc - _books.Clock.UtcNow;
            CodeText = $"Works once and expires in {(int)left.TotalMinutes}:{left.Seconds:00}.\nBoth devices must be on the same Wi-Fi.";
        }
        else
        {
            QrPng = null;
            CodeText = "That code is used up. Press New code for another.";
            LoadDevices();
        }
    }

    [RelayCommand]
    private void SetPassword()
    {
        bool had = HasPassword;
        if (Try(() => _books.Phones.SetPassword(Password)))
        {
            Password = string.Empty;
            HasPassword = true;
            Ok(had ? "Sync password changed. A connected phone stays connected." : "Sync password set. Now scan the code with the phone.");
            ShowNewCode();
        }
    }

    [RelayCommand(CanExecute = nameof(HasPassword))]
    private void NewCode()
    {
        Status = string.Empty;
        StatusIsError = false;
        ShowNewCode();
    }

    [RelayCommand]
    private void Remove(long id)
    {
        if (Try(() => _books.Phones.Revoke(id)))
        {
            LoadDevices();
            Ok("Phone removed. It has to connect again before it can send.");
        }
    }

    private void LoadDevices()
    {
        Devices.Clear();
        foreach (PhoneDevice d in _books.Phones.Devices())
        {
            Devices.Add(new DeviceRow(d.Id, d.Name, d.LastSeenUtc is DateTime seen ? "Last seen " + PhoneInboxViewModel.When(seen, _books.Clock) : "Not seen yet"));
        }

        HasDevices = Devices.Count > 0;
    }

    private void ShowNewCode()
    {
        QrPng = null;
        if (Server is null || _started)
        {
            Receive();
            return;
        }

        // Only the first start is slow enough to need the card.
        CodeText = "Starting the connection.";
        Run(new BusyState("Starting the connection", "The QR code appears when it is ready.", "Starting…"), Receive);
    }

    private bool _started;

    private void Receive()
    {
        try
        {
            if (Server is null)
            {
                throw new InvalidOperationException("Receiving is not available.");
            }

            Server.Start();
            _started = true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Fail(new Problem("Phone connection could not start", "Check that Windows Firewall allows Ostra and that this computer is on Wi-Fi.", "Try again", ShowNewCode), ex.Message);
            CodeText = "This computer could not start receiving.";
            return;
        }

        if (Server.Hosts.Count == 0)
        {
            CodeText = "This computer is not on a home network. Join the Wi-Fi, then press New code.";
            return;
        }

        PairCode code = _books.Phones.NewCode();
        Payload = JsonSerializer.Serialize(new
        {
            v = 1,
            server_id = _books.Phones.ServerId,
            name = Environment.MachineName,
            hosts = Server.Hosts,
            port = Server.Port,
            cert_sha256 = Server.Fingerprint,
            pair_code = code.Code,
        });
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(Payload, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        QrPng = png.GetGraphic(8);
        Tick();
    }
}
