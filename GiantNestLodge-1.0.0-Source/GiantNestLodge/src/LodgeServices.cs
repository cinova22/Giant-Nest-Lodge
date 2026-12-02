using System.Collections.Generic;
using UnityEngine;
using Awaken.TG.Main.Crafting;
using Awaken.TG.Main.Crafting.Cooking;
using Awaken.TG.Main.Crafting.AlchemyCrafting;
using Awaken.TG.Main.Locations;
using Awaken.TG.Main.Templates;
using Awaken.TG.Main.General.Configs;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Locations.Actions.Attachments;
using Awaken.TG.Main.VisualGraphUtils;
using Awaken.TG.MVC;

namespace GiantNestLodge {
    static class LodgeServices {
        internal static string Activate(Use use, Hero hero, StartCraftingAction native) {
            var tabs = native!=null && native.TabSetConfig.Dictionary!=null && native.TabSetConfig.Dictionary.Count>0
                ? new Dictionary<CraftingTabTypes,CraftingTemplate>(native.TabSetConfig.Dictionary) : Resolve(use,hero);
            if (tabs.Count==0) return "No matching native workstation template is loaded.";
            var config = new TabSetConfig(tabs);
            if (use == Use.Craft) World.Add(new Awaken.TG.Main.Locations.Gems.Upgrades.UpgradesUI(config));
            else VGUtils.ToggleCrafting(config);
            return null;
        }
        static Dictionary<CraftingTabTypes,CraftingTemplate> Resolve(Use use, Hero hero) {
            var allowed = use==Use.Cook ? CraftingTabTypes.Cooking :
                use==Use.Alchemy ? CraftingTabTypes.Alchemy : CraftingTabTypes.Handcrafting;
            var found = new Dictionary<CraftingTabTypes,CraftingTemplate>();
            // Resolve at interaction time. Templates can be prewarmed after the scene loads.
            var recipe = use==Use.Cook ? CraftingTabTypes.RecipeCooking :
                use==Use.Alchemy ? CraftingTabTypes.RecipeAlchemy : CraftingTabTypes.RecipeHandcrafting;
            // The fireplace and the portable apparatus have no housing station model.
            if (use!=Use.Craft) {
                string id=use==Use.Cook ? "0fb5c07944ea0634095fd97f7d2d34f7" : "a4fc5c231fe4d9642b31158035e8aa1d";
                var attachment=new TemplateReference("1d380415fb6bdab41815ec57e89e0c9e")
                    .TryGet<Awaken.TG.Main.Locations.Setup.LocationTemplate>();
                if(use==Use.Cook && attachment) {
                    var settings=attachment.GetComponentInChildren<StartCraftingAttachment>(true);
                    if(settings) AddTabs(settings.TabSetConfig,allowed,found);
                }
                if(!HasRecipe(found,recipe)) {
                    var standard=new TemplateReference(id).TryGet<CraftingTemplate>();
                    if(standard) found[recipe]=standard;
                    if(use==Use.Cook) found[CraftingTabTypes.ExperimentalCooking]=null;
                }
                if(HasRecipe(found,recipe)) return found;
            }
            foreach (var action in World.All<StartCraftingAction>()) {
                AddTabs(action.TabSetConfig,allowed,found);
                if (HasRecipe(found,recipe)) return found;
            }
            foreach (var station in Resources.FindObjectsOfTypeAll<StartCraftingAttachment>()) {
                if (!station.gameObject.scene.IsValid() || !station.gameObject.scene.isLoaded) continue;
                AddTabs(station.TabSetConfig, allowed, found);
                if (HasRecipe(found,recipe)) return found;
            }
            foreach (var camp in Resources.FindObjectsOfTypeAll<StartWyrdrepellingFireplaceAttachment>()) {
                if (use==Use.Craft) break;
                AddTabs(use==Use.Alchemy ? camp.AlchemyTabSetSetConfig : camp.TabSetSetConfig,allowed,found);
                if (HasRecipe(found,recipe)) return found;
            }
            if (use==Use.Craft) {
                var template=GameConstants.Get.GetBonfireCraftingUpgrade(hero.Development.BonfireCraftingLevel);
                if (template!=null) found[CraftingTabTypes.RecipeHandcrafting]=template;
            }
            else if (!HasRecipe(found,recipe)) {
                var templates=World.Services.TryGet<TemplatesProvider>(false);
                if (templates!=null && templates.AllLoaded) {
                    CraftingTemplate template=use==Use.Cook
                        ? UniqueRegular(templates.GetAllOfType<CookingTemplate>(TemplateTypeFlag.Regular))
                        : UniqueRegular(templates.GetAllOfType<AlchemyTemplate>(TemplateTypeFlag.Regular));
                    if (template!=null) found[recipe]=template;
                }
            }
            return found;
        }
        // Without a station configuration only an unambiguous regular recipe set is safe to use.
        static CraftingTemplate UniqueRegular<T>(IEnumerable<T> options) where T:CraftingTemplate {
            T first=null;
            foreach(var candidate in options) {
                if (!candidate) continue;
                if (first!=null && first!=candidate) return null;
                first=candidate;
            }
            return first;
        }
        static bool HasRecipe(Dictionary<CraftingTabTypes,CraftingTemplate> tabs,CraftingTabTypes key) {
            CraftingTemplate value;
            return tabs.TryGetValue(key,out value) && value!=null;
        }
        static void AddTabs(TabSetConfig config, CraftingTabTypes[] allowed,
                            Dictionary<CraftingTabTypes,CraftingTemplate> target) {
            if (config.Dictionary==null) return;
            foreach (var tab in allowed) {
                CraftingTemplate template;
                if (config.Dictionary.TryGetValue(tab,out template) &&
                    (template!=null || tab==CraftingTabTypes.ExperimentalCooking)) target[tab]=template;
            }
        }
    }
}
