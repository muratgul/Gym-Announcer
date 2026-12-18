using System.Security.Cryptography;
using System.Text;

namespace GymAnnouncer.App.Services;

public static class PinHelper
{
    public static string HashPin(string pin)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("GymAnnouncer:" + pin));
        return Convert.ToHexString(bytes);
    }

    public static bool VerifyPin(string pin, string? storedHash)
    {
        if (string.IsNullOrEmpty(storedHash)) return true;
        return string.Equals(HashPin(pin), storedHash, StringComparison.OrdinalIgnoreCase);
    }
}
