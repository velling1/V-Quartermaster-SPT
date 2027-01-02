using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace Quartermaster.Server;

public sealed partial class SptQuartermasterBackend
{
    // Use current profile and native database presets as evidence of installed
    // slot relationships. Never trust item IDs or arbitrary Upd supplied by clients.
    private AssemblyMaterializer CreateAssemblyBuilder(MongoId session,AssemblyPart[] parts)
    {
        if(!SavedAssembly.Valid(parts))throw new InvalidAssemblyException("Invalid saved build.");
        var profile=saves.GetProfile(session);
        var evidence=new AssemblyEvidence();
        evidence.Add(profile.CharacterData?.PmcData?.Inventory?.Items,3);
        if(profile.UserBuildData?.WeaponBuilds is {} weapons)
            foreach(var build in weapons)evidence.Add(build.Items,2);
        if(profile.UserBuildData?.EquipmentBuilds is {} equipment)
            foreach(var build in equipment)evidence.Add(build.Items,2);
        var root=new MongoId(parts[0].Template);
        if(presetHelper.GetPresets(root) is {} presets)
            foreach(var preset in presets)evidence.Add(preset.Items);
        evidence.Add(presetHelper.GetDefaultPreset(root)?.Items);
        return new AssemblyMaterializer(
            id=>itemHelper.GetItem(id).Value,
            id=>inventoryHelper.BelongsInQuestStash(id)||itemHelper.IsOfBaseclass(id,BaseClasses.AMMO),
            (id,allowed)=>itemHelper.IsOfBaseclass(id,allowed),
            itemHelper.GenerateUpdForItem,
            evidence);
    }

    private async Task<int> GiveAssembly(MongoId session,ItemCard card,int quantity,bool fir)
    {
        var items=new List<Item>();
        var builder=CreateAssemblyBuilder(session,card.Assembly!);
        for(int i=0;i<quantity;i++)items.AddRange(builder.Build(card.Assembly!));
        if(fir)itemHelper.SetFoundInRaid(items);
        mailSendService.SendSystemMessageToPlayer(session,"V'S QUARTERMASTER: Saved build × "+quantity,items);
        await saves.SaveProfileAsync(session);
        return quantity;
    }
}
