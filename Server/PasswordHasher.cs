using System;
using System.Security.Cryptography;

namespace CHEMICALEMULATION.Server
{
    internal static class PasswordHasher
    {
        // PBKDF2 parameters
        private const int Iterations = 100_000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        // Format: iter.salt_base64.hash_base64
        public static string Hash(string password)
        {
            var salt = new byte[SaltSize];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(salt);

            using var pbk = new Rfc2898DeriveBytes(password, salt, Iterations, HashAlgorithmName.SHA256);
            var hash = pbk.GetBytes(HashSize);

            return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
        }

        public static bool Verify(string password, string stored)
        {
            try
            {
                var parts = stored.Split('.', 3);
                if (parts.Length != 3) return false;
                var it = int.Parse(parts[0]);
                var salt = Convert.FromBase64String(parts[1]);
                var expected = Convert.FromBase64String(parts[2]);

                using var pbk = new Rfc2898DeriveBytes(password, salt, it, HashAlgorithmName.SHA256);
                var actual = pbk.GetBytes(expected.Length);
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }
            catch
            {
                return false;
            }
        }
    }
}
