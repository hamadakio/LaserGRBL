using System;
using System.Security.Cryptography;
using System.Text;

namespace LaserGRBL.AI
{
    /// <summary>
    /// Encrypts and decrypts sensitive API keys locally using Windows DPAPI (CurrentUser scope).
    /// </summary>
    public static class AiSecretStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LaserGRBL.AI.SecretStore.v1");

        public static string Protect(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
                return string.Empty;

            try
            {
                byte[] inputBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] protectedBytes = ProtectedData.Protect(inputBytes, Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(protectedBytes);
            }
            catch
            {
                return string.Empty;
            }
        }

        public static string Unprotect(string protectedBase64)
        {
            if (string.IsNullOrWhiteSpace(protectedBase64))
                return string.Empty;

            try
            {
                byte[] protectedBytes = Convert.FromBase64String(protectedBase64.Trim());
                byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
