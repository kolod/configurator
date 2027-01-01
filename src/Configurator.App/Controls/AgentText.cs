using System;
using System.Globalization;
using System.Linq;
using System.Text;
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

        /// <summary>For the dialog: also why the access has ended, or why the bridge is not connected.</summary>
        public static string Describe(AccessStatus status)
        {
            var failure = status.Failure == null ? null :
                string.Format(CultureInfo.CurrentCulture, AppText.Get(status.Failure.Kind), status.Failure.SystemCode.ToString(CultureInfo.InvariantCulture));
            if (failure != null && status.State == AccessState.Off)
                return failure;
            var text = failure != null ? AppText.Format("AgentAccess_CallsAgain", failure) :
                status.IsCalling ? AppText.Get("AgentAccess_Calling") :
                status.Agents.Count > 0 ? AppText.Format("AgentAccess_Connected", GetNames(status)) :
                status.Bridge != null ? AppText.Format("AgentAccess_BridgeConnected", status.Bridge.Name ?? status.Bridge.Address) : AppText.Get(status.State);
            return status.IsLogWorking ? text : text + " " + AppText.Get("AgentBar_NoLog");
        }

        /// <summary>For the bar, while a proposal waits for the person.</summary>
        public static string DescribeOpen(AgentServer server, Proposal proposal) => AppText.Format("AgentBar_Proposal", proposal.ChangeCount, GetMinutes(server, proposal));

        /// <summary>Begun minutes, so that there is never "0".</summary>
        public static int GetMinutes(AgentServer server, Proposal proposal) => (int)Math.Ceiling(server.GetTimeLeft(proposal).TotalMinutes);

        /// <summary>Why a proposal cannot be confirmed any more, or why nothing was written.</summary>
        public static string Describe(Proposal proposal)
        {
            switch (proposal.State)
            {
                case ProposalState.Expired:
                    return AppText.Get("Proposal_Expired");
                case ProposalState.Withdrawn:
                    return AppText.Get("Proposal_Withdrawn");
                case ProposalState.Refused:
                    return AppText.Get("Proposal_Refused");
            }

            switch (proposal.Cause)
            {
                case ProposalCause.Log:
                    return AppText.Get("Proposal_NoLog");
                case ProposalCause.Session:
                    return AppText.Get("Proposal_NoSession");
                case ProposalCause.Permission:
                    return AppText.Get("Proposal_NoPermission");
                default:
                    return AppText.Get("Write_NotStarted");
            }
        }

        /// <summary>
        /// The words of an agent for a field: with the line ends of Windows, and without characters that are not visible or that turn the direction of the
        /// text, because a person decides by what is seen.
        /// </summary>
        public static string ToPlainText(string text)
        {
            var result = new StringBuilder();
            foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
            {
                if (c == '\n')
                    result.Append(Environment.NewLine);
                else if (c == '\t' || char.IsControl(c))
                    result.Append(' ');
                else if (char.GetUnicodeCategory(c) != UnicodeCategory.Format)
                    result.Append(c);
            }

            return result.ToString();
        }

        private static string DescribeWork(AccessStatus status)
        {
            if (status.State == AccessState.Starting)
                return AppText.Get("AgentBar_Starting");
            if (status.IsCalling)
                return AppText.Get(status.Failure == null ? "AgentBar_Calling" : "AgentBar_NoBridge");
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
