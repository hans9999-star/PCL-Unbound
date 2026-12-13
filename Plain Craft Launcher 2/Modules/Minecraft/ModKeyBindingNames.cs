using PCL.Core.App.Localization;

namespace PCL;

/// <summary>
///     Minecraft 按键绑定的中文（及多语言）显示名表。<br/>
///     分支说明：<br/>
///     - options.txt 里的键名形如 <c>key_key.jump</c>（<c>key_</c> 前缀 + 游戏内 key 名）；<br/>
///     - 本表覆盖**原版全部按键**（含创造模式、旁观者、快捷栏 1–9、调试等），
///       以及 Fabric / NeoForge 常见模组按键；<br/>
///     - 表里没有的键（新模组）回退为「去掉前缀的游戏内名」，不会因此无法操作。
/// </summary>
internal static class ModKeyBindingNames
{
    /// <summary>游戏内键名（不含 key_ 前缀）→ 本地化键。</summary>
    private static readonly Dictionary<string, string> NameKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── 移动 ──
        ["key.forward"] = "KeyName.MoveForward",
        ["key.left"] = "KeyName.MoveLeft",
        ["key.back"] = "KeyName.MoveBack",
        ["key.right"] = "KeyName.MoveRight",
        ["key.jump"] = "KeyName.Jump",
        ["key.sneak"] = "KeyName.Sneak",
        ["key.sprint"] = "KeyName.Sprint",

        // ── 交互 ──
        ["key.attack"] = "KeyName.Attack",
        ["key.use"] = "KeyName.UseItem",
        ["key.pickItem"] = "KeyName.PickBlock",
        ["key.drop"] = "KeyName.DropItem",
        ["key.swapOffhand"] = "KeyName.SwapOffhand",
        ["key.inventory"] = "KeyName.Inventory",

        // ── 快捷栏 ──
        ["key.hotbar.1"] = "KeyName.Hotbar1",
        ["key.hotbar.2"] = "KeyName.Hotbar2",
        ["key.hotbar.3"] = "KeyName.Hotbar3",
        ["key.hotbar.4"] = "KeyName.Hotbar4",
        ["key.hotbar.5"] = "KeyName.Hotbar5",
        ["key.hotbar.6"] = "KeyName.Hotbar6",
        ["key.hotbar.7"] = "KeyName.Hotbar7",
        ["key.hotbar.8"] = "KeyName.Hotbar8",
        ["key.hotbar.9"] = "KeyName.Hotbar9",
        ["key.saveToolbarActivator"] = "KeyName.SaveHotbar",
        ["key.loadToolbarActivator"] = "KeyName.LoadHotbar",

        // ── 界面 ──
        ["key.chat"] = "KeyName.OpenChat",
        ["key.command"] = "KeyName.OpenCommand",
        ["key.playerlist"] = "KeyName.PlayerList",
        ["key.advancements"] = "KeyName.Advancements",
        ["key.socialInteractions"] = "KeyName.SocialScreen",
        ["key.recipeBook"] = "KeyName.RecipeBook",
        ["key.pause"] = "KeyName.Pause",
        ["key.console"] = "KeyName.DebugConsole",

        // ── 视角与画面 ──
        ["key.togglePerspective"] = "KeyName.TogglePerspective",
        ["key.smoothCamera"] = "KeyName.SmoothCamera",
        ["key.fullscreen"] = "KeyName.ToggleFullscreen",
        ["key.screenshot"] = "KeyName.Screenshot",
        ["key.zoom"] = "KeyName.Zoom",

        // ── 旁观者 ──
        ["key.spectatorOutlines"] = "KeyName.SpectatorOutlines",
        ["key.spectatorHotbar"] = "KeyName.SpectatorHotbar",

        // ── 单人游戏（创造/调试）──
        ["key.debug.reloadChunk"] = "KeyName.DebugReloadChunks",
        ["key.debug.showHitboxes"] = "KeyName.DebugShowHitboxes",
        ["key.debug.clearChat"] = "KeyName.DebugClearChat",
        ["key.debug.showAdvancedTooltips"] = "KeyName.DebugAdvancedTooltips",
        ["key.debug.cycleRenderDistance"] = "KeyName.DebugCycleRenderDistance",
        ["key.debug.showChunkBorders"] = "KeyName.DebugShowChunkBorders",
        ["key.debug.showChunkInfo"] = "KeyName.DebugShowChunkInfo",
        ["key.debug.profiler"] = "KeyName.DebugProfiler",
        ["key.debug.copyLocation"] = "KeyName.DebugCopyLocation",
        ["key.debug.copyRecreateCommand"] = "KeyName.DebugCopyRecreateCommand",
        ["key.debug.dumpTextureAtlas"] = "KeyName.DebugDumpTextures",
        ["key.debug.reloadResources"] = "KeyName.DebugReloadResources",
        ["key.debug.focusPause"] = "KeyName.DebugFocusPause",

        // ── 常见模组（Fabric / NeoForge 生态）──
        ["key.jade.show"] = "KeyName.ModJade",
        ["key.jei.showRecipe"] = "KeyName.ModJeiShowRecipe",
        ["key.jei.showUses"] = "KeyName.ModJeiShowUses",
        ["key.xaero.minimap"] = "KeyName.ModXaeroMinimap",
        ["key.xaero.worldmap"] = "KeyName.ModXaeroWorldmap",
        ["key.rei.showRecipe"] = "KeyName.ModReiShowRecipe",
        ["key.rei.showUses"] = "KeyName.ModReiShowUses",
        ["key.iris.toggleShaders"] = "KeyName.ModIrisShaders",
        ["key.sodium.settings"] = "KeyName.ModSodiumSettings",
        ["key.zoomify.zoom"] = "KeyName.ModZoomify",
        ["key.create.rotateMenu"] = "KeyName.ModCreateRotate",
        ["key.botania.lexica"] = "KeyName.ModBotaniaLexicon"
    };

    /// <summary>
    ///     取一个按键的显示名。<br/>
    ///     <paramref name="optionsKey" /> 是 options.txt 里的完整键名（如 <c>key_key.jump</c>）。
    /// </summary>
    public static string GetDisplayName(string optionsKey)
    {
        var inner = StripPrefix(optionsKey);

        // 先按完整游戏内名查（如 key.jump → KeyName.Jump）
        if (NameKeys.TryGetValue(inner, out var locKey))
        {
            var text = Lang.Text("Instance.KeyBind.Name." + locKey);
            if (!string.IsNullOrEmpty(text) && text != "Instance.KeyBind.Name." + locKey)
                return text;
        }

        // 回退：去掉 key. 前缀，转成可读形式
        return Humanize(inner);
    }

    /// <summary>去掉 options.txt 的 <c>key_</c> 前缀，得到游戏内键名。</summary>
    private static string StripPrefix(string optionsKey)
    {
        var s = optionsKey ?? "";
        if (s.StartsWith("key_", StringComparison.OrdinalIgnoreCase))
            s = s[4..];
        return s;
    }

    /// <summary>
    ///     把 <c>key.someThing</c> 之类的内部名转成可读形式（模组键的兜底）。<br/>
    ///     例如 <c>key.myMod.awesomeFeature</c> → <c>myMod - awesomeFeature</c>。
    /// </summary>
    private static string Humanize(string inner)
    {
        var s = inner;
        if (s.StartsWith("key.", StringComparison.OrdinalIgnoreCase)) s = s[4..];

        // 去掉命名空间段（模组键常为 namespace.feature）
        var parts = s.Split('.');
        if (parts.Length >= 2)
            return parts[0] + " - " + string.Join(" ", parts.Skip(1).Select(SplitCamel));

        return SplitCamel(s);
    }

    /// <summary>把 camelCase 拆成带空格的词（兜底显示更易读）。</summary>
    private static string SplitCamel(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new System.Text.StringBuilder(s.Length + 8);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(s[i - 1]))
                sb.Append(' ');
            sb.Append(i == 0 ? char.ToUpperInvariant(c) : c);
        }
        return sb.ToString();
    }
}
