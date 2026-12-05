using Dalamud.Configuration;
using System;
using System.Collections.Generic;
using HolyScreenSaver.Data;

namespace HolyScreenSaver;

public class CharacterStats
{
    public List<HudElement> SavedHudStates { get; set; } = new();
    public bool MoveBool { get; set; } = false;
    public float Speed { get; set; } = 5f;
}
[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool IsConfigWindowMovable { get; set; } = true;
    public bool SomePropertyToBeSavedAndWithADefault { get; set; } = true;

    public readonly Dictionary<ulong, CharacterStats> CharacterData = new();

    [NonSerialized]
    private readonly object _saveLock = new();

    public CharacterStats GetStats(ulong cid)
    {
        if (!CharacterData.ContainsKey(cid))
            CharacterData[cid] = new CharacterStats();

        return CharacterData[cid];
    }

    public void Save()
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            lock (_saveLock)
            {
                Plugin.PluginInterface.SavePluginConfig(this);
            }
        });
    }

    public void SaveSync()
    {
        lock (_saveLock)
        {
            Plugin.PluginInterface.SavePluginConfig(this);
        }
    }
}
