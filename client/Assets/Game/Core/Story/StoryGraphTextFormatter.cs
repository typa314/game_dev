using System;
using System.Text;
using Game.Core.Localization;
using Game.Domain;

namespace Game.Core.Story
{
    public static class StoryGraphTextFormatter
    {
        public static string Render(StoryBranchGraph graph, ILocalizationService localization)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (localization == null) throw new ArgumentNullException(nameof(localization));
            var text = new StringBuilder();
            text.AppendLine(localization.Get("text.ui.story.graph_progress", graph.VisitedNodes, graph.TotalNodes, graph.CompletionRate));
            text.AppendLine();
            foreach (var node in graph.Nodes)
            {
                if (node.IsVisited)
                {
                    string tag = node.IsEnding ? localization.Get("ui.story.graph_ending", node.EndingId ?? string.Empty) : localization.Get("ui.story.graph_node");
                    text.AppendLine($"✓ {node.NodeId} [{tag}]" + (node.Rating >= Rating.R18 ? " [R18]" : string.Empty));
                }
                else text.AppendLine(localization.Get("ui.story.graph_unknown"));

                foreach (var edge in graph.GetOutgoingEdges(node.NodeId))
                {
                    if (!node.IsVisited && !edge.IsTaken) continue;
                    string option = edge.OptionTextKey == null ? localization.Get("ui.story.graph_continue") : LocalizationResolver.Resolve(localization, edge.OptionTextKey);
                    string target = edge.IsTaken ? edge.ToNode : localization.Get("ui.story.graph_unknown");
                    string taken = edge.IsTaken ? " [" + localization.Get("ui.story.graph_taken") + "]" : string.Empty;
                    text.AppendLine($"   └──> {target} ({option}){taken}");
                }
            }
            return text.ToString();
        }
    }
}
