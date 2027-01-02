using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Screens;
using UnityEngine;

namespace Quartermaster.Client;

internal sealed partial class Overlay
{
    private void QueueMissingBuildParts()
    {
        if(!CanOrder||_bulkSending||Runner.CurrentScreen()!=EEftScreenType.EditBuild)return;
        try
        {
            var screen=UnityEngine.Object.FindFirstObjectByType<EditBuildScreen>();
            if(screen==null||!screen.gameObject.activeInHierarchy||screen.Item==null||screen.Item.TryCast<Weapon>()==null)
            {Status("Open a weapon build and select its weapon body first.");return;}
            // Use the game's own missing-parts calculation (the same editor
            // operation used when finding build parts), not a guess based on
            // what is visible in the stash. Include mods on the selected body.
            var installed=new Il2CppSystem.Collections.Generic.List<Mod>();
            if(screen._itemBody!=null&&screen._itemBody.TryCast<Weapon>() is {} body)
                foreach(var mod in body.Mods)if(mod!=null)installed.Add(mod);
            var missing=screen.GetMissingBuildItems(installed);
            if(missing==null){Status("The build editor could not determine missing parts.");return;}
            var templates=new List<string>();
            foreach(var item in missing)
                if(item!=null&&item.TryCast<Mod>()!=null)templates.Add(item.StringTemplateId);
            if(templates.Count==0){Status("No missing attachments for this build.",true);return;}
            var plan=BuildCart.MissingToQueue(templates,_cart.Select(x=>(x.Template,x.Quantity)));
            if(plan.Count==0){Status("All missing attachments are already in your cart.",true);SelectSection(Section.Cart);return;}
            var lines=new List<CartLine>();
            int skipped=0;
            foreach(var part in plan)
            {
                var item=_items.FirstOrDefault(c=>c.Id==part.Key&&c.Currency.Length==0);
                if(item==null||Protocol.ValidateAmount(item,part.Value,_tarcoins)!=null){skipped+=part.Value;continue;}
                lines.Add(new(Guid.NewGuid().ToString("N"),item.Id,part.Value,false));
            }
            if(lines.Count==0){Status("Missing parts are unavailable in Quartermaster's catalogue.");return;}
            if(_cart.Count+lines.Count>40){Status("Not enough cart space. Remove some lines, then try again.");return;}
            _cart.AddRange(lines);SelectSection(Section.Cart);
            Status("Queued "+lines.Sum(x=>x.Quantity)+" missing attachment(s)"+(skipped>0?" • "+skipped+" unavailable.":". Review the cart before delivery."),true);
        }
        catch(Exception ex)
        {
            Plugin.Logger.LogWarning("Quartermaster build parts unavailable: "+ex.Message);
            Status("Couldn't read missing build attachments. Try reopening Edit Build.");
        }
    }
}
