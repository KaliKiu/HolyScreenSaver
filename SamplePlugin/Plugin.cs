using Dalamud.Game.Command;
using Dalamud.Game.NativeWrapper;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HolyScreenSaver.Data;
using HolyScreenSaver.HudHandler;
using HolyScreenSaver.Windows;
using System;
using System.Collections.Generic;
using System.IO;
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

    public unsafe void InitializeHudStates()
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

        _knownElementIds.Clear();
        stats.SavedHudStates.Clear();
        _lastAddonRefresh = DateTime.UtcNow;

        var random = new Random();

        foreach (var dictionary in handler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                if (string.IsNullOrWhiteSpace(entry.Value))
                    continue;

                var addonPtr = handler.GetAddonPtr(entry.Value);
                if (addonPtr == nint.Zero)
                {
                    Log.Debug($"SKIP: {entry.Key} ({entry.Value}) not found in game memory (AddonPtr).");
                    continue;
                }

                var pos = handler.GetHotbarPosition(addonPtr);
                if (!pos.HasValue)
                {
                    Log.Debug($"SKIP: {entry.Key} ({entry.Value}) has no valid position (pos).");
                    continue;
                }

                var velocity = HolyScreenSaver.HudHandler.HudHandler.CreateRandomVelocity(stats.Speed, random);

                stats.SavedHudStates.Add(new HudElement
                {
                    ElementId = entry.Value,
                    FirstPosition = pos.Value,
                });
                _knownElementIds.Add(entry.Value);

                stats.SavedHudStates.Add(new HudElement
                {
                    ElementId = entry.Value,
                    FirstPosition = pos.Value,
                    scale = ((AtkUnitBase*)addonPtr)->Scale
                });
                handler.AddActiveHudElement(new ActiveHudElement
                {
                    ElementId = entry.Value,
                    AddonPtr = addonPtr,
                    CurrentPosition = pos.Value,
                    Velocity = velocity,
                });
            }
        }

        HudHandler = handler;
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

        MoveElements(stats);
    }

    private void MoveElements(CharacterStats stats)
    {
        if (HudHandler == null)
            return;

        foreach (var element in stats.SavedHudStates)
        {
            if (string.IsNullOrWhiteSpace(element.ElementId))
                continue;

            var activeElement = HudHandler.GetActiveHudElement(element.ElementId);
            if (activeElement == null || activeElement.AddonPtr == nint.Zero)
                continue;

            HudHandler.UpdateElementPosition(activeElement);
            HudHandler.HandleBouncing(activeElement);
        }
    }

    private unsafe void AddonRefresh()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var cid = PlayerState.ContentId;
        var stats = HudHandler.GetCharacterStats();
        if (cid == 0 || stats == null)
            return;

        if (_knownElementIds.Count != stats.SavedHudStates.Count)
        {
            _knownElementIds.Clear();
            foreach (var saved in stats.SavedHudStates)
            {
                if (!string.IsNullOrWhiteSpace(saved.ElementId))
                    _knownElementIds.Add(saved.ElementId);
            }
        }
        var rng = new Random();
        foreach (var dictionary in HudHandler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                if (!HudHandler.RefreshAndValidateAddon(entry.Value))
                    continue;

                var addonPtr = HudHandler.GetAddonPtr(entry.Value);
                if (addonPtr == nint.Zero || (AtkUnitBase*)addonPtr == null)
                    continue;
                var pos = HudHandler.GetHotbarPosition(addonPtr);
                if (!pos.HasValue)
                    continue;

                var velocity = HolyScreenSaver.HudHandler.HudHandler.CreateRandomVelocity(stats.Speed, rng);

                _knownElementIds.Add(entry.Value);

                HudHandler.AddActiveHudElement(new ActiveHudElement
                {
                    ElementId = entry.Value,
                    AddonPtr = addonPtr,
                    CurrentPosition = pos.Value,
                    Velocity = velocity,
                    scale = ((AtkUnitBase*)addonPtr)->Scale
                });
            }
        }
    }

    public void SetAndLoadHud()
    {
        if(HudHandler.GetCharacterStats().MoveBool)
        {
            SetHUDLayout();
        }
        else
        {
            LoadHUDLayout();
        }
    }

    public unsafe void SetHUDLayout()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var cid = PlayerState.ContentId;
        var stats = HudHandler.GetCharacterStats();
        if (cid == 0 || stats == null)
            return;
        foreach (var dictionary in HudHandler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                var addonPtr = HudHandler.GetAddonPtr(entry.Value);
                if (addonPtr == nint.Zero || (AtkUnitBase*)addonPtr == null)
                {
                    Log.Error("$Failed to get addon ptr for entry: {0}", entry.Value, " SetHudLayout");
                    continue;
                }
                var pos = HudHandler.GetHotbarPosition(addonPtr);
                if (!pos.HasValue)
                    continue;
                stats.SavedHudStates.Add(new HudElement
                {
                    ElementId = entry.Value,
                    FirstPosition = pos.Value,
                    scale = ((AtkUnitBase*)addonPtr)->Scale
                });

            }
        }
        Configuration.Save();
    }

    public unsafe void LoadHUDLayout()
    {
        if (_isDisposed || HudHandler == null)
            return;

        var cid = PlayerState.ContentId;
        var stats = HudHandler.GetCharacterStats();
        if (cid == 0 || stats == null)
            return;
        foreach (var dictionary in HudHandler.GetCategories())
        {
            if (dictionary == null)
                continue;

            foreach (var entry in dictionary)
            {
                var element = HudHandler.GetActiveHudElement(entry.Value);
                if (element == null || element.AddonPtr == nint.Zero)
                {
                    continue;
                }
                HudHandler.SetHotbarPosition(element, stats.SavedHudStates.Find(e => e.ElementId == entry.Value).FirstPosition);
                HudHandler.SetHotbarScale(element, stats.SavedHudStates.Find(e => e.ElementId == entry.Value).scale);
            }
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
        Configuration?.Save();
        ConfigWindow.Dispose();
        MainWindow.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
        => ConfigWindow.Toggle();

    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleMainUi() => MainWindow.Toggle();
}
