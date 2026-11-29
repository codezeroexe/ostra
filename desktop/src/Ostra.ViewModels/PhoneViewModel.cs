using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ostra.Core;
using Ostra.Core.Domain;
using Ostra.Core.Sync;

namespace Ostra.ViewModels;

/// <summary>A paired phone in the list.</summary>
public sealed record PairedPhoneRow(long Id, string Name, string Detail);

/// <summary>
/// Settings, then "Pair a phone" (SPEC §4): the sync password, phone sync on or off, the pairing QR code and the
/// phones already paired. Phones sync only while Ostra is open on this computer and both are on the same Wi-Fi.
/// </summary>
public sealed partial class PhoneViewModel : PageViewModel
{
    private readonly Books _books;
    private readonly IPhoneSync? _sync;
    private readonly Action<Action> _post;
    private readonly Func<DateTime> _utcNow;

    public PhoneViewModel(Books books, IPhoneSync? sync, Action<Action>? post = null, Func<DateTime>? utcNow = null)
        : base("Phone")
    {
        _books = books;
        _sync = sync;
        _post = post ?? (a => a());
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        if (sync is not null)
        {
            sync.DevicePaired += name => _post(() =>
            {
                HideCode();
                Refresh();
                Ok($"{name} is paired. It will sync whenever it is on this Wi-Fi and Ostra is open here.");
            });
        }

        Refresh();
    }

    public ObservableCollection<PairedPhoneRow> Devices { get; } = new();

    public bool HasDevices => Devices.Count > 0;

    /// <summary>False in tests and when the app started without sync (for example on a read-only books file).</summary>
    public bool IsAvailable => _sync is not null;

    public bool HasPassword => _books.Pairing.HasPassword;

    public string PasswordState => HasPassword ? "Set. Change it below if you need to." : "Not set yet. A phone asks for it once, when it pairs.";

    public bool IsRunning => _sync?.IsRunning == true;

    public bool IsStopped => IsAvailable && !IsRunning;

    public string SyncState => _sync switch
    {
        null => "Phone sync is not available in this window.",
        { IsRunning: true, IsAdvertised: true } s => $"On. Phones on this Wi-Fi find this computer by name (port {s.Port.ToString(CultureInfo.InvariantCulture)}).",
        { IsRunning: true } s => $"On, at {Addresses(s)} port {s.Port.ToString(CultureInfo.InvariantCulture)}.",
        { Problem: { } problem } => problem,
        _ => "Off. Phones can't send entries or get updates until it is on.",
    };

    public bool CanShowCode => IsRunning && HasPassword;

    [ObservableProperty]
    private string _newPassword = string.Empty;

    [ObservableProperty]
    private string _confirmPassword = string.Empty;

    /// <summary>What the QR code holds while it is shown; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingCode))]
    private string _qrPayload = string.Empty;

    [ObservableProperty]
    private string _codeText = string.Empty;

    [ObservableProperty]
    private string _codeExpires = string.Empty;

    public bool IsShowingCode => QrPayload.Length > 0;

    public override void Refresh()
    {
        Devices.Clear();
        foreach (PairedDevice d in _books.Pairing.Devices())
        {
            string seen = d.LastSeenAt is { Length: >= 10 } s ? "last synced " + Day(s) : "not synced yet";
            Devices.Add(new PairedPhoneRow(d.Id, d.Name, $"Paired {Day(d.PairedAt)}, {seen}"));
        }

        OnPropertyChanged(nameof(HasDevices));
        Changed();
    }

    /// <summary>Starts sync when Ostra opens, if it was on last time.</summary>
    public void StartIfEnabled()
    {
        if (_sync is not null && _books.Pairing.Enabled && HasPassword)
        {
            _sync.Start();
            Changed();
        }
    }

    [RelayCommand]
    private void SetPassword()
    {
        if (NewPassword != ConfirmPassword)
        {
            Fail("The two passwords are not the same.");
            return;
        }

        if (Try(() => _books.Pairing.SetPassword(NewPassword)))
        {
            NewPassword = string.Empty;
            ConfirmPassword = string.Empty;
            Ok("Password saved. Phones already paired stay paired.");
            Changed();
        }
    }

    [RelayCommand]
    private void TurnOn()
    {
        if (_sync is null)
        {
            return;
        }

        if (!HasPassword)
        {
            Fail("Set a password first.");
            return;
        }

        if (_sync.Start())
        {
            _books.Pairing.Enabled = true;
            Ok("Phone sync is on. If your computer asks whether Ostra may accept incoming connections, allow it.");
        }
        else
        {
            Fail(_sync.Problem ?? "Phone sync could not start.");
        }

        Changed();
    }

    [RelayCommand]
    private void TurnOff()
    {
        if (_sync is null)
        {
            return;
        }

        HideCode();
        _sync.Stop();
        _books.Pairing.Enabled = false;
        Ok("Phone sync is off. Entries wait on the phone until it is on again.");
        Changed();
    }

    [RelayCommand]
    private void ShowCode()
    {
        if (_sync is null || !CanShowCode)
        {
            Fail(HasPassword ? "Turn phone sync on first." : "Set a password first.");
            return;
        }

        IReadOnlyList<string> hosts = _sync.Addresses();
        if (hosts.Count == 0 && !_sync.IsAdvertised)
        {
            Fail("This computer is not on a network. Connect it to your home Wi-Fi and try again.");
            return;
        }

        string code = _sync.Codes.Create();
        QrPayload = new PairingQr(1, _books.Pairing.ServerId, "Ostra on " + Environment.MachineName, hosts, _sync.Port, _sync.CertificatePin, code).ToJson();
        CodeText = code;
        DateTime expires = _utcNow() + PairingCodes.Lifetime;
        CodeExpires = "Works once, until " + expires.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture) + ".";
        Ok("On the phone: open Ostra, tap Scan code and point it at this code. Then enter the password.");
    }

    [RelayCommand]
    private void HideCode()
    {
        _sync?.Codes.Clear();
        QrPayload = string.Empty;
        CodeText = string.Empty;
        CodeExpires = string.Empty;
    }

    [RelayCommand]
    private void RemoveDevice(PairedPhoneRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (Try(() => _books.Pairing.Remove(row.Id)))
        {
            Refresh();
            Ok($"{row.Name} is no longer paired. What it already sent stays in the Phone inbox.");
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(HasPassword));
        OnPropertyChanged(nameof(PasswordState));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsStopped));
        OnPropertyChanged(nameof(SyncState));
        OnPropertyChanged(nameof(CanShowCode));
    }

    private static string Addresses(IPhoneSync s)
    {
        IReadOnlyList<string> list = s.Addresses();
        return list.Count == 0 ? "no network" : string.Join(", ", list);
    }

    private static string Day(string iso) => DateOnly.TryParseExact(iso[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d) ? DateInput.ToDisplay(d) : iso;
}
