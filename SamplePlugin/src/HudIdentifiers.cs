using System.Collections.Generic;

namespace HolyScreenSaver.Data;

public class HudIdentifiers
{
    public static readonly Dictionary<string, string> Hotbars = new()
    {
        //all work
        { "Hotbar 0", "_ActionBar" },
        { "Hotbar 1", "_ActionBar01" },
        { "Hotbar 2", "_ActionBar02" },
        { "Hotbar 3", "_ActionBar03" },
        { "Hotbar 4", "_ActionBar04" },
        { "Hotbar 5", "_ActionBar05" },
        { "Hotbar 6", "_ActionBar06" },
        { "Hotbar 7", "_ActionBar07" },
        { "Hotbar 8", "_ActionBar08" },
        { "Hotbar 9", "_ActionBar09" },
        { "Cross Hotbar", "_ActionCross" },
        { "Pet Bar", "_ActionContents" },
    };

    public static readonly Dictionary<string, string> Combat = new()
    {
        { "Target Info (Combined)", "_TargetInfo" }, //works
        { "Target Info (HP Split)", "_TargetInfoHp" },
        { "Target Info (Buffs Split)", "_TargetInfoStatus" },
        { "Target Info (Cast Split)", "_TargetInfoCast" },
        { "Focus Target", "_FocusTargetInfo" }, //works
        { "Party List", "_PartyList" }, //works
        { "Enemy List", "_EnemyList" }, //works
        { "Limit Break", "_LimitBreak" }, //works
        { "Cast Bar", "_CastBar" }, //works
        { "Health/Parameter Bar", "_ParameterWidget" }, //works
        { "Status Effects (Self)", "_StatusCustomSelf" },
        { "Status Effects (Target)", "_StatusCustomTarget" },
        { "Status Effects (Debuffs)", "_StatusCustomDebuff" },
    };
    
    public static readonly Dictionary<string, string> World = new()
    {
        { "Mini-map", "_NaviMap" }, //works
        { "Duty List", "_QuestLog" },
        { "Scenario Guide", "_ScenarioTree" },
        { "Main Menu", "_MainCommand" }, //works
        { "Currency", "_Money" }, //works
        { "Inventory Grid", "_BagWidget" }, //works
        { "Experience Bar", "_Exp" },
        { "Server and Time Info", "_ServerTime" },
    };
}
