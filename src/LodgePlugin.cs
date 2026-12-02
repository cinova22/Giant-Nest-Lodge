using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Awaken.TG.Assets;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Locations.Attachments.Elements;
using Awaken.TG.Main.UI.RoguePreloader;
using Awaken.TG.Main.UI.TitleScreen.Loading;
using Awaken.TG.MVC;
using Awaken.TG.MVC.Domains;

[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace GiantNestLodge {
    [BepInPlugin(Id,"Giant Nest Lodge","1.0.0")]
    public sealed class LodgePlugin : BaseUnityPlugin {
        public const string Id="mountainlodge.giantnest";
        internal static LodgePlugin Instance;
        internal static ManualLogSource Log { get { return Instance.Logger; } }
        internal static readonly Vector3 Doorstep=new Vector3(250.589188f,443.905579f,-3868.003174f);
        const float BaseYaw=117.2788f;
        ConfigEntry<float> exteriorYaw;
        Quaternion ConfiguredRotation { get {
            float yaw=exteriorYaw!=null && LayoutFile.Finite(exteriorYaw.Value) ? exteriorYaw.Value : 0;
            return Quaternion.Euler(0,BaseYaw+yaw,0);
        } }
        internal static Quaternion Inward { get {
            if(!Instance) return Quaternion.Euler(0,BaseYaw,0);
            var ext=Instance.exterior;
            return ext!=null && ext.Root ? Quaternion.Euler(0,ext.Root.eulerAngles.y,0) : Instance.ConfiguredRotation;
        } }
        internal static Quaternion ExitFacing { get { return Inward*Quaternion.Euler(0,180,0); } }
        const string Forlorn="CampaignMap_Forlorn";
        ConfigEntry<float> foundation;
        ConfigEntry<float> offsetX,offsetY,offsetZ;
        ConfigEntry<float> arrivalX,arrivalY,arrivalZ;
        internal Vector3 ArrivalOffset { get { return new Vector3(arrivalX.Value,arrivalY.Value,arrivalZ.Value); } }
        internal Vector3 WantedArrival { get { return ExteriorBase+Inward*ArrivalOffset; } }
        internal string ResetArrival() {
            WriteArrival(Vector3.zero);
            return "Restored the authored doorstep. Exit checks run on each visit.";
        }
        internal string SaveArrival(Vector3 offset) {
            if(!LayoutFile.Finite(offset.x,offset.y,offset.z)) throw new ArgumentException("Arrival XYZ must be finite.");
            Vector3 safe; string reason;
            Physics.SyncTransforms();
            if (!LodgeArrival.Supported(Hero.Current,ExteriorBase+Inward*offset,out safe,out reason))
                return "Arrival not saved: "+reason;
            WriteArrival(offset); return "Saved arrival at "+safe.ToString("F3");
        }
        void WriteArrival(Vector3 offset) {
            bool auto=Config.SaveOnConfigSet;
            try {
                Config.SaveOnConfigSet=false;
                arrivalX.Value=offset.x; arrivalY.Value=offset.y; arrivalZ.Value=offset.z;
                Config.Save();
            } finally { Config.SaveOnConfigSet=auto; }
        }
        ConfigEntry<int> mip;
        internal int MipLevel { get { return Mathf.Clamp(mip.Value,-1,8); } }
        internal LodgeBuilder VisibleSite { get; private set; }
        internal float Lift { get { return Mathf.Clamp(foundation.Value,.18f,.95f); } }
        Vector3 ConfiguredLanding { get { var v=new Vector3(offsetX.Value,offsetY.Value,offsetZ.Value); return LayoutFile.Finite(v.x,v.y,v.z) ? Doorstep+v : Doorstep; } }
        internal Vector3 ExteriorBase { get { return exterior!=null && exterior.Root ? exterior.Root.position-Vector3.up*exterior.BuildLift : ConfiguredLanding; } }
        internal void CommitExterior() {
            if(VisibleSite!=exterior || exterior==null) throw new InvalidOperationException("Visit the exterior entrance.");
            if(Quaternion.Angle(exterior.Root.rotation,Inward)>.02f || (exterior.Root.localScale-Vector3.one).sqrMagnitude>.000001f)
                throw new InvalidOperationException("Exterior placement supports translation and yaw. Keep the root upright and at unit scale.");
            var delta=ExteriorBase-Doorstep;
            if(!LayoutFile.Finite(delta.x,delta.y,delta.z)) throw new InvalidOperationException("Invalid exterior offset.");
            bool autoSave=Config.SaveOnConfigSet;
            try {
                Config.SaveOnConfigSet=false;
                exteriorYaw.Value=Mathf.DeltaAngle(BaseYaw,exterior.Root.eulerAngles.y);
                offsetX.Value=delta.x; offsetY.Value=delta.y; offsetZ.Value=delta.z;
                Config.Save();
            } finally { Config.SaveOnConfigSet=autoSave; }
            exterior.RefitFooting();
            Logger.LogInfo("Saved exterior offset "+delta.ToString("F3"));
        }
        Harmony patches;
        LodgeBuilder exterior,room;
        Hero travelHero;
        string destination;
        bool arrived,exitPending;
        int exitAttempts,trip;
        float nextSiteCheck,requestedAt,lastPlacement;
        bool ready;
        internal bool UsingLodgeDoor { get { return destination!=null; } }
        void Awake() {
            Instance=this;
            BackupExistingFiles();
            exteriorYaw=Config.Bind("Placement","ExteriorYawOffset",0f,"Degrees about the world vertical from the original lodge orientation.");
            foundation=Config.Bind("Placement","FloorAboveDoorstep",.36f,"Height above the saved landing, in metres.");
            LodgeInput.ExportShortcut=Config.Bind("Editing","ExportShortcut",new KeyboardShortcut(KeyCode.None),
                "Optional layout export shortcut. None uses only LodgeEditor.Export().");
            offsetX=Config.Bind("Placement","ExteriorOffsetX",0f,"World X metres from the original doorstep.");
            offsetY=Config.Bind("Placement","ExteriorOffsetY",0f,"World Y metres from the original doorstep.");
            offsetZ=Config.Bind("Placement","ExteriorOffsetZ",0f,"World Z metres from the original doorstep.");
            arrivalX=Config.Bind("Placement","ArrivalRight",0f,"Metres right of exterior doorstep.");
            arrivalY=Config.Bind("Placement","ArrivalUp",0f,"Metres above exterior doorstep.");
            arrivalZ=Config.Bind("Placement","ArrivalInward",0f,"Metres toward the exterior door.");
            mip=Config.Bind("Rendering","RequestedMip",0,"0 for full detail, 1 or 2 for less VRAM, -1 for automatic streaming.");
            Logger.LogInfo("Configured lodge export shortcut: "+LodgeInput.ExportShortcut.Value);
            gameObject.AddComponent<LodgePanel>();
            patches=new Harmony(Id);
            try {
                LodgeArrival.Install(patches);
                LodgeScene.Install(patches);
                LodgeRendering.Install(patches);
                LodgeInput.Install(patches);
                patches.Patch(AccessTools.Method(typeof(Awaken.TG.Main.Locations.StartCraftingAction),"OnStart"),
                    prefix:new HarmonyMethod(AccessTools.Method(typeof(NativeFurniture),"BeforeCrafting")));
                SceneManager.sceneUnloaded+=Unloaded;
                ready=true;
                Logger.LogInfo("Giant Nest Lodge 1.0.0 registered.");
            } catch(Exception ex) {
                patches.UnpatchSelf(); Logger.LogError(ex);
            }
        }
        void BackupExistingFiles() {
            var folder=System.IO.Path.Combine(LayoutStore.DirectoryPath,"before-1.0.0");
            var marker=System.IO.Path.Combine(folder,"backup-complete.txt");
            if(System.IO.File.Exists(marker)) return;
            System.IO.Directory.CreateDirectory(folder);
            foreach(var path in new[]{Config.ConfigFilePath,LayoutStore.Active}) {
                if(!System.IO.File.Exists(path)) continue;
                var backup=System.IO.Path.Combine(folder,System.IO.Path.GetFileName(path));
                if(!System.IO.File.Exists(backup)) {
                    string tmp=backup+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try { System.IO.File.Copy(path,tmp); System.IO.File.Move(tmp,backup); }
                    finally { if(System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); }
                }
            }
            System.IO.File.WriteAllText(marker,"Initial 1.0.0 backup completed in UTC "+DateTime.UtcNow.ToString("O"));
        }
        internal void SnapshotExterior(string prefix) {
            Config.Save();
            System.IO.File.Copy(Config.ConfigFilePath,prefix+".lodge.cfg",false);
        }
        void Unloaded(Scene scene) {
            if (room!=null && room.Scene.handle==scene.handle) { room.Dispose(); room=null; }
            if (exterior!=null && exterior.Scene.handle==scene.handle) { exterior.Dispose(); exterior=null; }
        }
        void OnDestroy() {
            LodgeArrival.Clear();
            SceneManager.sceneUnloaded-=Unloaded;
            if (patches!=null) patches.UnpatchSelf();
            if (room!=null) room.Dispose();
            if (exterior!=null) exterior.Dispose();
            LodgeScene.ReleaseUnload();
            Instance=null;
        }
        internal void BuildInterior(Scene scene) {
            if (room!=null) room.Dispose();
            room=new LodgeBuilder(scene,LodgeBuilder.RoomOrigin,Quaternion.identity);
            room.BuildRoom();
        }
        internal void ThroughDoor(Hero hero,bool entering) {
            if (!ready || destination!=null || LoadingScreenUI.IsLoading || !ScenePreloader.IsLoadingCompleted || hero.IsPortaling) return;
            var service=World.Services.Get<SceneService>();
            if (service.MainSceneRef==null || service.MainSceneRef.Name!=Forlorn) return;
            var current=service.ActiveSceneRef;
            if (current==null || current.Name!=(entering ? Forlorn : LodgeScene.Name)) return;
            var target=entering ? LodgeScene.Reference : service.MainSceneRef;
            if(!entering && exterior!=null) {
                Vector3 safe; string why;
                if(!LodgeArrival.Resolve(hero,WantedArrival,ExteriorBase,out safe,out why)) {
                    Logger.LogWarning("Lodge exit stayed indoors: "+why);
                    if(room!=null && room.Editor) room.Editor.Notify("Exit stayed indoors: "+why); return;
                }
            }
            LodgeArrival.Clear(); exitAttempts=0; exitPending=false; trip++;
            destination=target.Name; travelHero=hero; requestedAt=Time.unscaledTime; arrived=false;
            Logger.LogInfo("Lodge door: "+current.Name+" -> "+target.Name);
            try { ScenePreloader.ChangeMap(target); }
            catch { CancelTravel(); throw; }
        }
        void CancelTravel() { destination=null; travelHero=null; arrived=false; exitPending=false; trip++; }
        void Update() {
            if (!ready) return;
            try { Tick(); }
            catch(Exception e) { Logger.LogError(e); nextSiteCheck=Time.unscaledTime+3f; }
        }
        int lastExport=-1;
        internal void ExportVisible() {
            if(VisibleSite==null || lastExport==Time.frameCount) return;
            lastExport=Time.frameCount;
            if(VisibleSite.Editor) VisibleSite.Editor.Export();
            else {
                System.IO.Directory.CreateDirectory(LayoutStore.DirectoryPath);
                VisibleSite.Finishes.Cancel();
                VisibleSite.Finishes.CaptureExteriorPoses(); VisibleSite.SaveAssemblyPose(); CommitExterior();
                SnapshotExterior(System.IO.Path.Combine(LayoutStore.DirectoryPath,"exterior-"+LayoutStore.Stamp()));
                Logger.LogInfo("Exterior config saved alongside layout backups. Survey: "+VisibleSite.ExportLayout());
            }
        }
        void Tick() {
            VisibleSite=null;
            var hero=Hero.Current;
            if (hero==null || hero.HasBeenDiscarded || World.Services==null) { CancelTravel(); return; }
            var service=World.Services.TryGet<SceneService>(false);
            if (service==null || service.ActiveSceneRef==null) return;
            string active=service.ActiveSceneRef.Name;
            if(!LoadingScreenUI.IsLoading) VisibleSite=active==LodgeScene.Name ? room :
                (active==Forlorn && (hero.Coords-ExteriorBase).sqrMagnitude<60f*60f ? exterior : null);
            if (!LoadingScreenUI.IsLoading && hero.MainViewInitialized && Input.GetKeyDown(KeyCode.F8) &&
                (Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift)))
                Logger.LogInfo("Native asset survey: "+AssetSurvey.Write(hero.Coords));
            if(VisibleSite!=null && LodgeInput.ExportPressed()) ExportVisible();
            if (destination!=null) {
                if (!ReferenceEquals(hero,travelHero)) CancelTravel();
                else if (destination==active && hero.MainViewInitialized) {
                    bool entering=active==LodgeScene.Name;
                    if(entering) {
                        Vector3 entry=LodgeBuilder.Entry;
                        if((!arrived || (!LoadingScreenUI.IsLoading && (hero.Coords-entry).sqrMagnitude>3f)) &&
                            Time.unscaledTime-lastPlacement>.35f) {
                            lastPlacement=Time.unscaledTime; arrived=true;
                            var arrival=new TeleportDestination {position=entry, Rotation=Quaternion.identity};
                            hero.TeleportTo(arrival,null,true,false);
                        }
                        if(arrived && !LoadingScreenUI.IsLoading && (hero.Coords-entry).sqrMagnitude<=3f) CancelTravel();
                    } else FinishExit(hero,service);
                } else if (!LoadingScreenUI.IsLoading && Time.unscaledTime-requestedAt>8f) {
                    Logger.LogWarning("Lodge scene transition cancelled before the destination became active.");
                    CancelTravel();
                }
            }
            if (Time.unscaledTime<nextSiteCheck) return;
            nextSiteCheck=Time.unscaledTime+.3f;
            if (exterior!=null) { exterior.RefreshMaterials(); exterior.Stream(VisibleSite==exterior); }
            if(room!=null) room.Stream(VisibleSite==room);
            if (active==LodgeScene.Name && room!=null && hero.MainViewInitialized) {
                room.RefreshMaterials();
                if (LodgeScene.IsInitialized) room.Furnish();
                // On a full load let the game restore the saved floor and facing.
                if (destination==null && !LoadingScreenUI.IsLoading && !room.InRoom(hero.Coords))
                    hero.TeleportTo(LodgeBuilder.Entry,Quaternion.identity,null,true);
            }
            if (active!=Forlorn || service.IsAdditiveScene || !hero.MainViewInitialized ||
                (hero.Coords-ExteriorBase).sqrMagnitude>180f*180f) return;
            EnsureExterior(service);
            if (!LoadingScreenUI.IsLoading && destination==null && InLegacyRoom(hero.Coords,Lift)) {
                Vector3 safe; string why;
                if(LodgeArrival.Resolve(hero,WantedArrival,ExteriorBase,out safe,out why))
                    hero.TeleportTo(safe,ExitFacing,null,true);
            }
        }
        void FinishExit(Hero hero,SceneService service) {
            if(arrived) { if(!LoadingScreenUI.IsLoading) CancelTravel(); return; }
            if(exitPending && (LoadingScreenUI.IsLoading || hero.IsPortaling || Time.unscaledTime-lastPlacement<1f)) return;
            EnsureExterior(service);
            if(exterior==null) return;
            Vector3 landing; string why;
            bool valid=LodgeArrival.Resolve(hero,WantedArrival,ExteriorBase,out landing,out why);
            if(!valid || exitAttempts>=2) {
                if(LoadingScreenUI.IsLoading || Time.unscaledTime-requestedAt<3f) return;
                Logger.LogWarning("Returning to lodge: "+(valid ? "native teleport did not complete" : why));
                trip++; exitPending=false; arrived=false; destination=LodgeScene.Name; requestedAt=Time.unscaledTime;
                ScenePreloader.ChangeMap(LodgeScene.Reference); return;
            }
            exitAttempts++; exitPending=true; lastPlacement=Time.unscaledTime;
            Logger.LogInfo("Exit landing "+landing.ToString("F3")+": "+why);
            int currentTrip=trip;
            var target=new TeleportDestination {position=landing, Rotation=ExitFacing};
            hero.TeleportTo(target,delegate {
                if(trip!=currentTrip || !ReferenceEquals(hero,travelHero)) return;
                arrived=true; exitPending=false;
                LodgeArrival.Arm(hero,landing);
            },true,true);
        }
        void EnsureExterior(SceneService service) {
            float lift=Lift;
            if (exterior==null) {
                var scene=service.MainSceneRef.LoadedScene;
                if (!scene.isLoaded) return;
                var site=new LodgeBuilder(scene,ConfiguredLanding+Vector3.up*lift,Inward);
                try { site.BuildExterior(lift); exterior=site; }
                catch { site.Dispose(); throw; }
            }
        }
        internal bool InLegacyRoom(Vector3 world,float lift) {
            var p=Quaternion.Inverse(Inward)*(world-ExteriorBase-Vector3.up*lift);
            return Mathf.Abs(p.x)<2.70f && p.z>1.44f && p.z<8.72f &&
                ((p.y>-.30f && p.y<5.95f-Mathf.Abs(p.x)*.77f) ||
                 (p.y>31.70f && p.y<39.30f-Mathf.Abs(p.x)*.77f));
        }
    }
}
