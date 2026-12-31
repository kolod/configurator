using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Configurator.Core.Routing
{
    /// <summary>
    /// The calculations of SCRAM-SHA-256(-PLUS), RFC 5802 and RFC 7677. Each side proves that it has the key without
    /// sending it, and the channel binding ties the proof to the certificate of this connection (research R-1).
    /// </summary>
    internal static class Scram
    {
        /// <summary>Between the main program and a router; another exchange has another name.</summary>
        public const string User = "configurator";
        public const string Header = "p=tls-server-end-point,,";
        public const int Iterations = 4096;
        public const int MaxIterations = 100000;
        public const int MinNonceLength = 18;

        public static string CreateNonce() => Convert.ToBase64String(CreateRandom(24));

        public static byte[] CreateRandom(int count)
        {
            var bytes = new byte[count];
            using (var generator = RandomNumberGenerator.Create())
                generator.GetBytes(bytes);
            return bytes;
        }

        public static byte[] Salt(string password, byte[] salt, int iterations)
        {
            using (var derivation = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256))
                return derivation.GetBytes(32);
        }

        public static byte[] Hmac(byte[] key, string text)
        {
            using (var hmac = new HMACSHA256(key))
                return hmac.ComputeHash(Encoding.UTF8.GetBytes(text));
        }

        public static byte[] Hash(byte[] data)
        {
            using (var hash = SHA256.Create())
                return hash.ComputeHash(data);
        }

        public static byte[] Xor(byte[] first, byte[] second) => first.Select((b, i) => (byte)(b ^ second[i])).ToArray();

        /// <summary>Takes the same time wherever the first difference is.</summary>
        public static bool AreEqual(byte[] first, byte[] second)
        {
            if (first.Length != second.Length)
                return false;
            var difference = 0;
            for (var i = 0; i < first.Length; i++)
                difference |= first[i] ^ second[i];
            return difference == 0;
        }

        public static string BindingText(string header, byte[] binding) => Convert.ToBase64String(Encoding.ASCII.GetBytes(header).Concat(binding).ToArray());

        /// <summary>The values of a message that consists of exactly these attributes in this order.</summary>
        /// <exception cref="FormatException"/>
        public static string[] Split(string message, string attributes)
        {
            var parts = message.Split(',');
            if (parts.Length != attributes.Length || parts.Where((p, i) => p.Length < 3 || p[0] != attributes[i] || p[1] != '=').Any())
                throw new FormatException("Not the expected message.");
            return parts.Select(p => p.Substring(2)).ToArray();
        }
    }

    /// <summary>The side of the main program, for one connection.</summary>
    internal sealed class ScramClient
    {
        private readonly string _user;
        private readonly string _password;
        private readonly string _header;
        private readonly byte[] _binding;
        private readonly string _nonce;
        private byte[] _expected;

        public ScramClient(RouterKey key, byte[] binding, string user = Scram.User) : this(user, key.Password, Scram.Header, binding, Scram.CreateNonce())
        {
        }

        /// <summary>For the example of the standard.</summary>
        internal ScramClient(string user, string password, string header, byte[] binding, string nonce)
        {
            _user = user;
            _password = password;
            _header = header;
            _binding = binding;
            _nonce = nonce;
        }

        private string FirstBare => $"n={_user},r={_nonce}";

        public string Start() => _header + FirstBare;

        /// <exception cref="FormatException">The answer is not one of a router.</exception>
        public string Prove(string serverFirst)
        {
            var parts = Scram.Split(serverFirst, "rsi");
            var salt = Convert.FromBase64String(parts[1]);
            // Few iterations would help somebody to guess the key, many would keep the program busy.
            if (!parts[0].StartsWith(_nonce, StringComparison.Ordinal) || parts[0].Length == _nonce.Length ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations < Scram.Iterations || iterations > Scram.MaxIterations)
                throw new FormatException("Not the expected message.");
            if (salt.Length < 8)
                throw new FormatException("The salt is too short.");

            var salted = Scram.Salt(_password, salt, iterations);
            var final = $"c={Scram.BindingText(_header, _binding)},r={parts[0]}";
            var message = $"{FirstBare},{serverFirst},{final}";
            var clientKey = Scram.Hmac(salted, "Client Key");
            _expected = Scram.Hmac(Scram.Hmac(salted, "Server Key"), message);
            return final + ",p=" + Convert.ToBase64String(Scram.Xor(clientKey, Scram.Hmac(Scram.Hash(clientKey), message)));
        }

        /// <summary>Whether the other side has proved the key too.</summary>
        public bool IsRight(string serverFinal) =>
            _expected != null && serverFinal == "v=" + Convert.ToBase64String(_expected);
    }

    /// <summary>What a router needs to check proofs; made once at its start, because it takes a moment.</summary>
    internal sealed class ScramSecret
    {
        public ScramSecret(RouterKey key) : this(key.Password, Scram.CreateRandom(16), Scram.Iterations)
        {
        }

        /// <summary>For the example of the standard.</summary>
        internal ScramSecret(string password, byte[] salt, int iterations)
        {
            var salted = Scram.Salt(password, salt, iterations);
            Salt = salt;
            Iterations = iterations;
            StoredKey = Scram.Hash(Scram.Hmac(salted, "Client Key"));
            ServerKey = Scram.Hmac(salted, "Server Key");
        }

        public byte[] Salt { get; }
        public int Iterations { get; }
        public byte[] StoredKey { get; }
        public byte[] ServerKey { get; }
    }

    /// <summary>The side of the router, for one connection.</summary>
    internal sealed class ScramServer
    {
        private readonly string _user;
        private readonly ScramSecret _secret;
        private readonly string _header;
        private readonly byte[] _binding;
        private readonly string _ownNonce;
        private string _firstMessages;
        private string _nonce;

        public ScramServer(ScramSecret secret, byte[] binding, string user = Scram.User) : this(user, secret, Scram.Header, binding, Scram.CreateNonce())
        {
        }

        /// <summary>For the example of the standard.</summary>
        internal ScramServer(string user, ScramSecret secret, string header, byte[] binding, string nonce)
        {
            _user = user;
            _secret = secret;
            _header = header;
            _binding = binding;
            _ownNonce = nonce;
        }

        /// <exception cref="FormatException">The first message is not one of the main program.</exception>
        public string Answer(string clientFirst)
        {
            if (!clientFirst.StartsWith(_header, StringComparison.Ordinal))
                throw new FormatException("Not the expected message.");
            var bare = clientFirst.Substring(_header.Length);
            var parts = Scram.Split(bare, "nr");
            if (parts[0] != _user || parts[1].Length < Scram.MinNonceLength)
                throw new FormatException("Not the expected message.");
            _nonce = parts[1] + _ownNonce;
            var answer = $"r={_nonce},s={Convert.ToBase64String(_secret.Salt)},i={_secret.Iterations.ToString(CultureInfo.InvariantCulture)}";
            _firstMessages = bare + "," + answer;
            return answer;
        }

        /// <summary>The own proof, or null if that of the main program is wrong.</summary>
        public string Check(string clientFinal)
        {
            var expected = $"c={Scram.BindingText(_header, _binding)},r={_nonce}";
            var end = clientFinal.IndexOf(",p=", StringComparison.Ordinal);
            if (_nonce == null || end < 0 || clientFinal.Substring(0, end) != expected)
                return null;
            byte[] proof;
            try
            {
                proof = Convert.FromBase64String(clientFinal.Substring(end + 3));
            }
            catch (FormatException)
            {
                return null;
            }

            var message = _firstMessages + "," + expected;
            if (proof.Length != _secret.StoredKey.Length)
                return null;
            var clientKey = Scram.Xor(proof, Scram.Hmac(_secret.StoredKey, message));
            return Scram.AreEqual(Scram.Hash(clientKey), _secret.StoredKey) ? "v=" + Convert.ToBase64String(Scram.Hmac(_secret.ServerKey, message)) : null;
        }
    }
}
