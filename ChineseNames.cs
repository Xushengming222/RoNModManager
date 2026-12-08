namespace RoNModManager;

public static class ChineseNames
{
    static readonly Dictionary<string,(string Name,string Purpose)> Known=new(StringComparer.OrdinalIgnoreCase)
    {
        ["steel"]=("警员硬如钢铁", "头盔/防弹面甲头部限伤；可选 PAK 将玩家与队员基础血量设为500。"),
        ["compat"]=("AI、无陷阱与500血量兼容补丁", "合并 No Crack、NoTraps 与警员血量包的重叠配置；更新源模组后需重建。"),
        ["gore"]=("伤口与血腥效果重制", "重制伤口形变、头部损伤与出口伤等视觉效果。原名 Gore Rework V2。"),
        ["blood"]=("动态流血与伤口", "增加身体、衣物和地面的动态血迹；Shift+B 打开设置菜单。"),
        ["nocrack"]=("嫌疑人 AI 调整", "调整嫌疑人命中率、反应、士气及难度变体；原名 No Crack For You。"),
        ["notraps"]=("全难度无陷阱", "关闭配置中的门上陷阱生成；地图硬编码机关不保证受此配置影响。"),
        ["tmr"]=("TMR2 后坐力调整", "后坐力相关的蓝图模组；具体可调参数以作者说明和游戏内菜单为准。"),
        ["female"]=("女性嫌疑人扩展包", "调整女性嫌疑人的出场配置。原名 Female Suspects Pack。"),
        ["gasmask"]=("防毒面具共存", "调整防毒面具的装备共存规则。原名 Gas Mask Coexistence。"),
        ["stress"]=("SWAT 队员无压力", "调整指挥官模式中的队员压力规则。原名 No Stress for SWAT。"),
        ["mercy"]=("对恐怖分子不留情", "调整评分与处罚规则。原名 No Mercy for Terrorists。"),
        ["legs"]=("超级腿部能力", "腿部能力增强模组，具体参数以作者说明为准。原名 Super Legs。"),
        ["heal"]=("免流血与呼吸回血", "流血/呼吸恢复相关调整。原名 No Bleed and Breath Heal。"),
        ["ue4ss-runtime"]=("UE4SS 共享加载器", "运行脚本模组的共享依赖；仍有脚本需要时不能单独移除。")
    };
    public static ModLabel Lookup(ModRecord mod)
    {
        var id=mod.Id.StartsWith("loose-")?mod.Id[6..]:mod.Id;
        if(!Known.TryGetValue(id,out var known))
        {
            var file=mod.Files.FirstOrDefault(f=>f.Path.EndsWith(".pak",StringComparison.OrdinalIgnoreCase));
            if(file!=null)
            {
                var name=Path.GetFileName(file.Path).ToLowerInvariant();
                Known.TryGetValue(Catalog.Identify(name).Key,out known);
                if(string.IsNullOrEmpty(known.Name))
                {
                    if(name.Contains("playerlimiteditor"))known=("玩家人数上限编辑器","编辑玩家人数上限；支持的模式与上限以作者说明为准。");
                    else if(name.Contains("submachinegunassecondaryweapon"))known=("冲锋枪作为副武器","允许将冲锋枪作为副武器使用。");
                    else if(name.Contains("taser_60_ammo_range"))known=("电击枪弹药与射程增强","调整电击枪的弹药容量与射程。");
                    else if(name.Contains("improved_chemlights"))known=("改良荧光棒","调整荧光棒效果或配置，具体强度和数量以作者说明为准。");
                }
            }
        }
        return string.IsNullOrEmpty(known.Name)?new ModLabel {ChineseName=mod.Name,Description="暂未收录中文用途。可点击“中文名称/用途”添加自己的中文名；软件保留原名与实际文件名。"}:new ModLabel {ChineseName=known.Name,Description=known.Purpose};
    }
}

public partial class Manager
{
    public ModLabel GetLabel(ModRecord mod)=>Store.Labels.TryGetValue(mod.Id,out var value)?value:ChineseNames.Lookup(mod);
    public void SetLabel(ModRecord mod,string chineseName,string description)
    {
        if(string.IsNullOrWhiteSpace(chineseName)||chineseName.Trim().Length>100||description.Length>1000)throw new IOException("中文名需填写且不超过100字，用途不超过1000字。");
        using var l=Lock();EnsureNoPending();var before=Store;var next=Clone(before);
        next.Labels[mod.Id]=new ModLabel {ChineseName=chineseName.Trim(),Description=description.Trim()};
        Commit(before,next,[],"保存中文名称与用途");
    }
}
