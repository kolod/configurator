using System.Globalization;
using System.Linq;
using Configurator.App.Localization;
using Configurator.Core.Agents;

namespace Configurator.App.Controls
{
    /// <summary>What the windows say about the access of agents. Their names are only what they tell about themselves.</summary>
    internal static class AgentText
    {
        /// <summary>In one line, for the bar.</summary>
        public static string DescribeShort(AccessStatus status)
        {
            var text = DescribeWork(status);
            return status.IsLogWorking ? text : text + SourceNames.Separator + AppText.Get("AgentBar_NoLog");
        }

        /// <summary>For the dialog: also why the access has ended.</summary>
        public static string Describe(AccessStatus status)
        {
            if (status.Failure != null)
                return string.Format(CultureInfo.CurrentCulture, AppText.Get(status.Failure.Kind), status.Failure.SystemCode.ToString(CultureInfo.InvariantCulture));
            var text = status.Agents.Count == 0 ? AppText.Get(status.State) : AppText.Format("AgentAccess_Connected", GetNames(status));
            return status.IsLogWorking ? text : text + " " + AppText.Get("AgentBar_NoLog");
        }

        private static string DescribeWork(AccessStatus status)
        {
            if (status.State == AccessState.Starting)
                return AppText.Get("AgentBar_Starting");
            var work = status.Work;
            if (work == null)
                return status.Agents.Count == 0 ? AppText.Get("AgentBar_Waiting") : AppText.Format("AgentBar_Connected", GetNames(status));
            var (name, kind) = (GetName(work.Agent), AppText.Get(work.Kind));
            return work.Total > 0 ? AppText.Format("AgentBar_Counted", name, kind, work.Done, work.Total) : AppText.Format("AgentBar_Working", name, kind);
        }

        private static string GetNames(AccessStatus status) => string.Join(", ", status.Agents.Select(a => GetName(a.Name)).Distinct());
        private static string GetName(string name) => name ?? AppText.Get("AgentBar_Unnamed");
    }
}
