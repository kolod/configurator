using System;
using System.Collections.Generic;
using System.Linq;

namespace Configurator.Core.Agents
{
    /// <summary>What the person can permit agents, each by itself (FR-002). The version of the program is always told.</summary>
    [Flags]
    public enum AgentFunctions
    {
        None = 0,

        /// <summary>To list the interfaces of the computer.</summary>
        Interfaces = 1,

        /// <summary>To get data from descriptions and from the open file.</summary>
        Files = 2,

        /// <summary>To search for devices.</summary>
        Search = 4,

        /// <summary>To connect a device and read parameters.</summary>
        Read = 8,

        /// <summary>To propose changes of parameters.</summary>
        Write = 16,

        /// <summary>To propose changes of the open file, and to create new files.</summary>
        ChangeFiles = 32,
        All = 63
    }

    public enum AgentConnectionKind { Direct, Bridge }

    /// <summary>The names in tools, log and settings; they do not depend on the language.</summary>
    internal static class FunctionNames
    {
        private static readonly IReadOnlyDictionary<AgentFunctions, string> Names = new Dictionary<AgentFunctions, string>
        {
            [AgentFunctions.Interfaces] = "interfaces", [AgentFunctions.Files] = "files", [AgentFunctions.Search] = "search", [AgentFunctions.Read] = "read",
            [AgentFunctions.Write] = "write", [AgentFunctions.ChangeFiles] = "change-files"
        };

        public static IReadOnlyList<string> Get(AgentFunctions functions) => Names.Where(n => functions.HasFlag(n.Key)).Select(n => n.Value).ToList();

        /// <summary>Unknown names, perhaps of a later version, count for nothing.</summary>
        public static AgentFunctions Parse(string text)
        {
            var words = text?.Split(' ') ?? new string[0];
            return Names.Where(n => words.Contains(n.Value)).Aggregate(AgentFunctions.None, (all, n) => all | n.Key);
        }
    }
}
