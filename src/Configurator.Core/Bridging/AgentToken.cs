using System;
using Configurator.Core.Routing;

namespace Configurator.Core.Bridging
{
    /// <summary>The access data of the agents: 32 random bytes, written as 43 characters of base64url. Independent of the key for the MCP server (FR-016).</summary>
    public sealed class AgentToken
    {
        private const int Length = 32;
        private const int TextLength = 43;

        private readonly byte[] _bytes;

        private AgentToken(byte[] bytes) => _bytes = bytes;

        /// <summary>For the settings of an agent.</summary>
        public string Text => Convert.ToBase64String(_bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static AgentToken Create() => new AgentToken(Scram.CreateRandom(Length));

        public static bool TryParse(string text, out AgentToken token)
        {
            token = null;
            if (text == null || text.Length != TextLength)
                return false;
            try
            {
                token = new AgentToken(Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') + "="));
                // Of the last character only 4 bits are used; another way to write the same is refused.
                return token.Text == text;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>Whether an agent has sent this token. Takes the same time wherever the first difference is.</summary>
        internal bool Matches(string text) => TryParse(text, out var other) && Scram.AreEqual(Scram.Hash(_bytes), Scram.Hash(other._bytes));

        /// <summary>Without the token itself.</summary>
        public override string ToString() => nameof(AgentToken);
    }
}
