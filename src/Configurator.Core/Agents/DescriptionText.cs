using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Configurator.Core.Descriptions;
using Configurator.Core.Problems;
using Configurator.Core.Text;

namespace Configurator.Core.Agents
{
    /// <summary>
    /// The text of a description for agents, without the values that it tells about secret parameters: the default, what a condition compares them with, and
    /// what a step before a restore writes (FR-040 of specs/008-mcp-server).
    /// </summary>
    internal sealed class DescriptionText
    {
        public const string Replacement = "(hidden)";

        /// <summary>A shorter one is found too often by chance, and says little.</summary>
        private const int MinLength = 3;

        private readonly DeviceDescription _description;
        private readonly IReadOnlyList<Regex> _secrets;

        /// <param name="description">Read from these bytes.</param>
        public DescriptionText(byte[] bytes, DeviceDescription description)
        {
            _description = description;
            var places = new HashSet<(int, int)>();
            var texts = new HashSet<string>();
            foreach (var item in description.Items.Where(AgentValues.IsSecret))
            {
                var value = item.Representation.Default;
                if (value == null)
                    continue;
                places.Add((value.Position.Line, value.Position.Column));
                texts.Add(value.Constant?.Text ?? value.Special.ToString());
            }

            var conditions = description.Conditions.Values.Concat(new[] { description.Running }).Concat(description.Identification.Match)
                .Concat(description.Items.SelectMany(i => new[] { i.WriteIf, i.VisibleIf }));
            foreach (var constant in conditions.SelectMany(c => c.SelfAndInner()).OfType<ComparisonCondition>().Where(c => IsSecret(c.Item)).SelectMany(c => c.Constants))
            {
                places.Add((constant.Position.Line, constant.Position.Column));
                texts.Add(constant.Text);
            }

            foreach (var step in description.Restore.Unlock.Concat(description.Restore.Commit).Where(s => s.ValueNode != null && IsSecret(s.Item)))
            {
                places.Add((step.ValueNode.Line, step.ValueNode.Column));
                texts.Add(step.ValueNode.Value);
            }

            _secrets = texts.Where(t => t != null && t.Trim().Length >= MinLength).Select(t => new Regex(@"(?<!\w)" + Regex.Escape(t.Trim()) + @"(?!\w)", RegexOptions.CultureInvariant)).ToList();
            var text = new UTF8Encoding(false).GetString(bytes).TrimStart('\uFEFF');
            HasSecrets = places.Count > 0;
            Text = HasSecrets ? Hide(ScalarReplacer.Replace(text, places, Replacement)) : text;
        }

        public string Text { get; }

        /// <summary>Something was left out, so an agent cannot give the text back.</summary>
        public bool HasSecrets { get; }

        /// <summary>The message of a problem can name the value that is wrong.</summary>
        public string Hide(Problem problem) => _description.Items.Any(i => AgentValues.IsSecret(i) && (problem.Subject == i.Key.ToString() || problem.Subject == i.Parameter.Number))
            ? Replacement : Hide(ProblemText.Get(problem, "en"));

        private string Hide(string text) => _secrets.Aggregate(text, (t, s) => s.Replace(t, Replacement));

        /// <summary>Also one of several subparameters.</summary>
        private bool IsSecret(ItemReference reference) => reference != null &&
            (_description.Find(reference.Key) is Item item ? AgentValues.IsSecret(item) : _description.Items.Any(i => i.Parameter.Number == reference.Key.Number && AgentValues.IsSecret(i)));
    }
}
