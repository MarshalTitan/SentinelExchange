using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;

namespace SentinelExchange;

internal sealed partial class Feature
{
    private bool drawingInHub;

    // Called synchronously while Hub has its active ImGui child open. Reuse the same
    // model, draft, safety checks, order actions and save callbacks as the main UI.
    internal unsafe bool DrawHub(string input)
    {
        if (disposed || drawingInHub || (player != null && !Live)) return false;
        var requested = input switch
        {
            "" => settings.Page >= 0 && settings.Page < Pages.Length ? settings.Page : 0,
            "wallet"=>0, "rewards"=>1, "shopping" or "list"=>2, "appraisals"=>3,
            "history"=>4, "plugins"=>5, "settings"=>6, "planner"=>7, "vendors" or "workshop"=>8,
            _ => -1
        };
        if ((uint)requested >= Pages.Length) return false;
        var ctx = ImGui.GetCurrentContext();
        if (ctx.Handle == null || ctx.CurrentWindowStack.Size < 2) return false;
        using var hostTheme = EmbeddedTheme.Inherit();
        drawingInHub = true;
        try
        {
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##ExchangeSection", Pages[requested].Label))
            {
                try
                {
                    foreach (var page in Pages)
                        if (ImGui.Selectable(page.Label,page.Id == requested)) requested = page.Id;
                }
                finally { ImGui.EndCombo(); }
            }
            // Opening Hub on Exchange's Appearance tab must not move the standalone tab.
            if (requested != settings.Page && (input.Length != 0 || requested != 0 || settings.Page < Pages.Length))
                settings.Page = requested;
            var shown = ImGui.BeginChild("##ExchangePanel" + requested,Vector2.Zero,false,ImGuiWindowFlags.HorizontalScrollbar);
            try
            {
                if (!shown) return true;
                var area = ImGui.GetContentRegionAvail();
                // The host scale already includes DPI. Preserve the old fallback for older Hubs.
                float unit = .78f * (hostTheme.Present ? hostTheme.Scale :
                    Math.Max(.25f,ImGui.GetIO().FontGlobalScale) * settings.Design.TextScale);
                unit = Math.Clamp(area.X / 810f,unit * .8f,unit);
                var width = Math.Max(810,area.X / unit);
                var start = ImGui.GetCursorScreenPos();
                Draw(requested,new(start,unit,width,area.Y / unit));
                // Hand-painted canvas elements do not extend ImGui's horizontal scroll limit.
                ImGui.SetCursorScreenPos(new(start.X,ImGui.GetCursorScreenPos().Y));
                ImGui.Dummy(new Vector2(width * unit,1));
                return true;
            }
            finally { ImGui.EndChild(); }
        }
        finally { drawingInHub = false; }
    }
}
