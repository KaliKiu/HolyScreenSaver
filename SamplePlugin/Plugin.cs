using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HolyScreenSaver.Data;
using HolyScreenSaver.Windows;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace HolyScreenSaver;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;

    public HolyScreenSaver.HudHandler.HudHandler? HudHandler { get; private set; }

    private const string CommandName = "/holy";
    private static readonly TimeSpan AddonRefreshInterval = TimeSpan.FromSeconds(5);

    public Configuration Configuration { get; init; }
    public readonly WindowSystem WindowSystem = new("HolyScreenSaver");
    private ConfigWindow ConfigWindow { get; init; }
    private MainWindow MainWindow { get; init; }

    private readonly HashSet<string> _knownElementIds = new(StringComparer.Ordinal);
    private readonly Random _rng = new();
    private DateTime _lastAddonRefresh = DateTime.MinValue;
    private bool _isDisposed;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        ConfigWindow = new ConfigWindow(this);
        MainWindow = new MainWindow(this);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle HolyScreenSaver window."
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        ClientState.Login += OnLogin;
        ClientState.Logout += OnLogout;
        Framework.Update += OnUpdate;

        if (ClientState.IsLoggedIn && PlayerState.ContentId != 0)
            InitializeHudStates();
    }

    public void InitializeHudStates()
    {
        if (_isDisposed)
            return;

        TeardownSession();

        var cid = PlayerState.ContentId;
        if (cid == 0)
        {
            Log.Warning("[HolyScreenSaver] Skipped InitializeHudStates: ContentId is 0.");
            return;
        }

        var stats = Configuration.GetStats(cid);
        if (stats == null)
        {
            Log.Error($"[HolyScreenSaver] Failed to resolve CharacterStats for ContentId {cid}.");
            return;
        }

        var handler = new HolyScreenSaver.HudHandler.HudHandler(GameGui);
        handler.SetCharacterStats(stats);
        HudHandler = handler;

        _lastAddonRefresh = DateTime.UtcNow;

        foreach (var dictionary in handler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                if (!string.IsNullOrWhiteSpace(entry.Value))
                    TryRegisterElement(entry.Value, stats);
            }
        }

        Configuration.Save();
    }

    public void OnUpdate(IFramework framework)
    {
        if (_isDisposed || !ClientState.IsLoggedIn || HudHandler == null)
            return;

        var stats = HudHandler.GetCharacterStats();
        if (stats == null || !stats.MoveBool)
            return;

        var now = DateTime.UtcNow;
        if (now - _lastAddonRefresh > AddonRefreshInterval)
        {
            AddonRefresh();
            _lastAddonRefresh = now;
        }

        MoveElements();
    }

    private void MoveElements()
    {
        if (HudHandler == null)
            return;

        foreach (var elementId in _knownElementIds)
        {
            var activeElement = HudHandler.GetActiveHudElement(elementId);
            if (activeElement == null || activeElement.AddonPtr == nint.Zero)
                continue;

            HudHandler.UpdateElementPosition(activeElement);
            HudHandler.HandleBouncing(activeElement);
        }
    }

    private void AddonRefresh()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var stats = HudHandler.GetCharacterStats();
        if (PlayerState.ContentId == 0 || stats == null)
            return;

        bool configChanged = false;

        foreach (var dictionary in HudHandler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                var elementId = entry.Value;
                if (string.IsNullOrWhiteSpace(elementId))
                    continue;

                if (_knownElementIds.Contains(elementId))
                {
                    if (HudHandler.GetActiveHudElement(elementId) != null)
                    {
                        HudHandler.RefreshAndValidateAddon(elementId);
                        continue;
                    }

                    _knownElementIds.Remove(elementId);
                }

                if (TryRegisterElement(elementId, stats))
                    configChanged = true;
            }
        }

        if (configChanged)
            Configuration.Save();
    }

    public void SetAndLoadHud()
    {
        if (_isDisposed || HudHandler == null)
            return;

        if (HudHandler.GetCharacterStats().MoveBool)
            SetHUDLayout();
        else
            LoadHUDLayout();
    }

    // Captures current HUD positions/scales into config and resets ActiveHudElement state to start from here
    public unsafe void SetHUDLayout()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var stats = HudHandler.GetCharacterStats();
        if (PlayerState.ContentId == 0 || stats == null)
            return;

        foreach (var elementId in _knownElementIds)
        {
            var element = HudHandler.GetActiveHudElement(elementId);
            if (element == null)
                continue;

            if (element.AddonPtr == nint.Zero && !HudHandler.RefreshAndValidateAddon(elementId))
                continue;

            var pos = HudHandler.GetHotbarPosition(element.AddonPtr);
            if (!pos.HasValue)
                continue;

            float currentScale = ((AtkUnitBase*)element.AddonPtr)->Scale;

            element.CurrentPosition = pos.Value;
            element.scale = currentScale;
            element.Velocity = HolyScreenSaver.HudHandler.HudHandler.CreateRandomVelocity(stats.Speed, _rng);

            UpsertSavedHudState(stats, element.ElementId, pos.Value, currentScale);
        }

        Configuration.Save();
    }

    // Restores saved HUD layout and resets ActiveHudElement position, scale, and velocity
    public void LoadHUDLayout()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var stats = HudHandler.GetCharacterStats();
        if (PlayerState.ContentId == 0 || stats == null)
            return;

        foreach (var saved in stats.SavedHudStates)
        {
            if (saved == null || string.IsNullOrWhiteSpace(saved.ElementId))
                continue;

            var element = HudHandler.GetActiveHudElement(saved.ElementId);
            if (element == null)
                continue;

            float targetScale = saved.scale > 0.01f ? saved.scale : 1f;

            element.CurrentPosition = saved.FirstPosition;
            element.scale = targetScale;
            element.Velocity = HolyScreenSaver.HudHandler.HudHandler.CreateRandomVelocity(stats.Speed, _rng);

            if (element.AddonPtr != nint.Zero || HudHandler.RefreshAndValidateAddon(saved.ElementId))
            {
                HudHandler.SetHotbarPosition(element, saved.FirstPosition);
                HudHandler.SetHotbarScale(element, targetScale);
            }
        }
    }

    private unsafe bool TryRegisterElement(string elementId, CharacterStats stats)
    {
        if (HudHandler == null)
            return false;

        var addonPtr = HudHandler.GetAddonPtr(elementId);
        if (addonPtr == nint.Zero || (AtkUnitBase*)addonPtr == null)
            return false;

        var pos = HudHandler.GetHotbarPosition(addonPtr);
        if (!pos.HasValue)
            return false;

        float currentScale = ((AtkUnitBase*)addonPtr)->Scale;

        HudHandler.AddActiveHudElement(new ActiveHudElement
        {
            ElementId = elementId,
            AddonPtr = addonPtr,
            CurrentPosition = pos.Value,
            Velocity = HolyScreenSaver.HudHandler.HudHandler.CreateRandomVelocity(stats.Speed, _rng),
            scale = currentScale
        });
        _knownElementIds.Add(elementId);

        if (!stats.SavedHudStates.Exists(e => e.ElementId == elementId))
        {
            stats.SavedHudStates.Add(new HudElement
            {
                ElementId = elementId,
                FirstPosition = pos.Value,
                scale = currentScale
            });
            return true;
        }

        return false;
    }

    private static void UpsertSavedHudState(CharacterStats stats, string elementId, Vector2 position, float scale)
    {
        var existing = stats.SavedHudStates.Find(e => e.ElementId == elementId);
        if (existing != null)
        {
            existing.FirstPosition = position;
            existing.scale = scale;
        }
        else
        {
            stats.SavedHudStates.Add(new HudElement
            {
                ElementId = elementId,
                FirstPosition = position,
                scale = scale
            });
        }
    }

    private void TeardownSession()
    {
        _knownElementIds.Clear();
        _lastAddonRefresh = DateTime.MinValue;

        if (HudHandler == null)
            return;

        HudHandler.Dispose();
        HudHandler = null;
    }

    private void OnLogin()
    {
        if (_isDisposed)
            return;

        InitializeHudStates();
    }

    private void OnLogout(int type, int code)
    {
        if (HudHandler != null)
            HudHandler.GetCharacterStats().MoveBool = false;

        TeardownSession();
        Configuration?.Save();
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;

        ClientState.Login -= OnLogin;
        ClientState.Logout -= OnLogout;
        Framework.Update -= OnUpdate;

        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;

        TeardownSession();

        WindowSystem.RemoveAllWindows();
        Configuration?.SaveSync();
        ConfigWindow.Dispose();
        MainWindow.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
        => ConfigWindow.Toggle();

    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleMainUi() => MainWindow.Toggle();
}
