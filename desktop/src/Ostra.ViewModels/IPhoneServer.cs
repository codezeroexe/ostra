namespace Ostra.ViewModels;

/// <summary>The network side of phone sync. The desktop app supplies it; screens only need these facts.</summary>
public interface IPhoneServer
{
    bool IsListening { get; }

    int Port { get; }

    /// <summary>Hex SHA-256 of the certificate the phone must see.</summary>
    string Fingerprint { get; }

    /// <summary>Addresses the phone can try, the likeliest first.</summary>
    IReadOnlyList<string> Hosts { get; }

    /// <summary>Starts listening. Does nothing if already listening; throws if it cannot.</summary>
    void Start();
}
