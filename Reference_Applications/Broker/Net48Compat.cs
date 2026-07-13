// net48 fallbacks for BCL APIs not present on .NET Framework. Compiled only for net48/net472;
// on modern .NET the callers use the framework APIs directly (this file is then empty).
#if NETFRAMEWORK
internal static class Net48Compat
{
    // Constant-time byte comparison, replacing CryptographicOperations.FixedTimeEquals.
    internal static bool FixedTimeEquals(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length)
        {
            return false;
        }

        int diff = 0;
        for (int i = 0; i < a.Length; i++)
        {
            diff |= a[i] ^ b[i];
        }

        return diff == 0;
    }
}
#endif
