using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using HolyScreenSaver.Data;
using HolyScreenSaver.HudHandler;
using HolyScreenSaver.Windows;
using Lumina.Data.Parsing.Scd;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using static FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMJIFarmManagement;

using AtkUnitBase = FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase;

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
    public HolyScreenSaver.HudHandler.HudHandler HudHandler { get; private set; }

    private const string CommandName = "/pmycommand";

    public Configuration Configuration { get; init; }

    public readonly WindowSystem WindowSystem = new("SamplePlugin");
    private ConfigWindow ConfigWindow { get; init; }
    private MainWindow MainWindow { get; init; }
    private IFramework framework;

    private readonly HashSet<string> _knownElementIds = new();

    private DateTime _lastAddonRefresh = DateTime.MinValue;
    
    public Plugin()
    {
        this.HudHandler = new HolyScreenSaver.HudHandler.HudHandler(GameGui);
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        InitializeHudStates();
        var goatImagePath = Path.Combine(PluginInterface.AssemblyLocation.Directory?.FullName!, "goat.png");

        ConfigWindow = new ConfigWindow(this);
        MainWindow = new MainWindow(this, goatImagePath);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = ""
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;

        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        this.framework = Framework;
       
        this.framework.Update += OnUpdate;
    }
    public void InitializeHudStates()
    {
        this._lastAddonRefresh = DateTime.Now;
        var cid = PlayerState.ContentId;
        if (cid == 0) return;
        var stats = Configuration.GetStats(cid);
        var random = new Random();
        stats.SavedHudStates.Clear();
        this.HudHandler.clearActiveHudElements();

        foreach (var dictionary in this.HudHandler.categories)
        {
            foreach (var entry in dictionary)
            {
                var AddonPtr = this.HudHandler.GetAddonPtr(entry.Value);
                if (AddonPtr == nint.Zero)
                {
                    Log.Error($"SKIP: {entry.Key} ({entry.Value}) was not found in game memory.(AddonPtr)");
                    continue;
                }
                var pos = this.HudHandler.getHotbarPosition(AddonPtr);
                if(!pos.HasValue)
                {
                    Log.Error($"SKIP: {entry.Key} ({entry.Value}) was not found in game memory.(pos)");
                    continue;
                }

                double angleRadians = random.NextDouble() * 2.0 * Math.PI;
                float velX = stats.Speed * (float)Math.Cos(angleRadians);
                float velY = stats.Speed * (float)Math.Sin(angleRadians);

                stats.SavedHudStates.Add(new HudElement
                {
                    ElementId = entry.Value,
                    FirstPosition = pos.Value,
                });
                this.HudHandler.addActiveHudElement(new ActiveHudElement
                {
                    ElementId = entry.Value,
                    AddonPtr = AddonPtr,
                    CurrentPosition = pos.Value,
                    Velocity = new Vector2(velX, velY)
                });
            }
        }
        Configuration.Save();
        this.HudHandler.characterstats = Configuration.GetStats(cid);
    }
    /*public void ResetAllElements()
    {
        var cid = PlayerState.ContentId;
        CharacterStats stats = Configuration.GetStats(cid);

        foreach (var element in stats.SavedHudStates)
        {
            Log.Debug($"Resetting {element.ElementId} to {element.FirstPosition}");
            element.CurrentPosition = element.FirstPosition;
            HudHandler.UpdateElementPosition(element);

        }
    }*/
    public void OnUpdate(IFramework framework)
    {
        if (!this.HudHandler.characterstats.MoveBool)
            return;

        if (DateTime.UtcNow - this._lastAddonRefresh > TimeSpan.FromSeconds(5))
        {
            AddonRefresh();
            _lastAddonRefresh = DateTime.UtcNow;
        }

        MoveElements();
    }
    
    private void MoveElements()
    {
        foreach(var element in this.HudHandler.characterstats.SavedHudStates)
        {
            var activeElement = this.HudHandler.getActiveHudElement(element.ElementId);
            if (activeElement == null)
            {
                Log.Error($"ActiveHudElement not found for ElementId: {element.ElementId}");
                continue;
            }

            this.HudHandler.UpdateElementPosition(activeElement); 
            this.HudHandler.HandleBouncing(activeElement);
            //Log.Debug($"{element.ElementId} is now at {activeElement.CurrentPosition} with velocity {activeElement.Velocity}");
        }
    }
    private void AddonRefresh()
    {
        var cid = PlayerState.ContentId;
        if (cid == 0) return;

        var stats = this.HudHandler.characterstats;

        // Sync lookup cache once if empty
        if (_knownElementIds.Count != stats.SavedHudStates.Count)
        {
            _knownElementIds.Clear();
            foreach (var saved in stats.SavedHudStates)
                _knownElementIds.Add(saved.ElementId);
        }

        foreach (var dictionary in this.HudHandler.categories)
        {
            foreach (var entry in dictionary)
            {
                if (_knownElementIds.Contains(entry.Value))
                    continue;

                var addonPtr = this.HudHandler.GetAddonPtr(entry.Value);
                if (addonPtr == nint.Zero)
                    continue;

                var pos = this.HudHandler.getHotbarPosition(addonPtr);
                if (!pos.HasValue)
                    continue;

                double angleRadians = this.HudHandler._rng.NextDouble() * 2.0 * Math.PI;
                float velX = stats.Speed * (float)Math.Cos(angleRadians);
                float velY = stats.Speed * (float)Math.Sin(angleRadians);

                stats.SavedHudStates.Add(new HudElement
                {
                    ElementId = entry.Value,
                    FirstPosition = pos.Value,
                });
                _knownElementIds.Add(entry.Value);

                this.HudHandler.addActiveHudElement(new ActiveHudElement
                {
                    ElementId = entry.Value,
                    AddonPtr = addonPtr,
                    CurrentPosition = pos.Value,
                    Velocity = new Vector2(velX, velY)
                });
            }
        }
    }
    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        
        WindowSystem.RemoveAllWindows();
        Configuration?.Save();
        ConfigWindow.Dispose();
        MainWindow.Dispose();
        this.HudHandler?.Dispose();

        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        MainWindow.Toggle();
    }
    
    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleMainUi() => MainWindow.Toggle();
}
