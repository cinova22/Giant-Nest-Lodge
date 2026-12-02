using System;
using System.Collections.Generic;
using UnityEngine;
using Awaken.TG.Main.Heroes;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Heroes.Items.Attachments;
using Awaken.TG.Main.Locations;
using Awaken.TG.Main.Locations.Setup;
using Awaken.TG.Main.Locations.Attachments.Attachment;
using Awaken.TG.Main.Locations.Attachments.Elements;
using Awaken.TG.Main.Localization;
using Awaken.TG.Main.Templates;
using Awaken.TG.MVC;
using Object=UnityEngine.Object;

namespace GiantNestLodge {
    internal sealed class StashVisual : MonoBehaviour {
        internal bool ready;
        internal Renderer legacyBody;
        internal BoxCollider solid,prompt;
        MeshFilter[] parts;
        internal void Fit() {
            if(!solid || !prompt) return;
            if(parts==null) parts=GetComponentsInChildren<MeshFilter>(true);
            Fit(solid,0f); Fit(prompt,.01f);
        }
        void Fit(BoxCollider box,float padding) {
            Bounds result=new Bounds(); bool any=false;
            foreach(var part in parts) {
                if(!part || !part.sharedMesh || !part.gameObject.activeInHierarchy) continue;
                NativeBounds.Include(box.transform,part.transform,part.sharedMesh.bounds,ref result,ref any);
            }
            if(!any) return;
            var size=result.size+Vector3.one*padding;
            if((box.center-result.center).sqrMagnitude>1e-10f) box.center=result.center;
            if((box.size-size).sqrMagnitude>1e-10f) box.size=size;
        }
        void LateUpdate() {if(ready) Fit();}
    }
    enum Use { Craft, Alchemy, Cook }
    sealed class NativeFurniture : IDisposable {
        readonly Transform parent;
        readonly NativeArt art;
        readonly LodgeEditor editor;
        internal Transform cask,hearth;
        readonly List<Location> locations=new List<Location>();
        readonly Dictionary<string,LocationTemplate> regional=new Dictionary<string,LocationTemplate>();
        internal readonly List<GameObject> stashFallback=new List<GameObject>();
        internal readonly List<Transform> locationViews=new List<Transform>();
        bool spawned;
        StartCraftingAction ownEquipment;
        internal static StartCraftingAction EquipmentAction;
        internal static bool BeforeCrafting(StartCraftingAction __instance) {
            if(!ReferenceEquals(EquipmentAction,__instance)) return true;
            var error=LodgeServices.Activate(Use.Craft,Hero.Current,__instance);
            if(error!=null) LodgePlugin.Log.LogWarning(error);
            return false;
        }
        const float Deck=LodgeBuilder.Deck;
        internal NativeFurniture(Transform parent,NativeArt art,LodgeEditor editor) { this.parent=parent; this.art=art; this.editor=editor; }

        internal void SpawnLocations() {
            if (spawned || !parent || World.Services==null) return;
            var provider=World.Services.TryGet<TemplatesProvider>(false);
            if (provider==null || !provider.AllLoaded) return;
            spawned=true;
            var scene=World.Services.Get<Awaken.TG.MVC.Domains.SceneService>();
            LodgePlugin.Log.LogInfo("Furnishing "+scene.ActiveSceneRef.Name+": additive="+scene.IsAdditiveScene+
                ", openWorld="+scene.IsOpenWorld+", allowsWyrdnight="+scene.AllowsWyrdnight);

            // The housing menu gets its displayed names from the furniture items. Some regional
            // pieces have only numbered editor filenames, so prefer a positive in-game name match.
            try { FindRegionalDiningSet(provider); }
            catch(Exception ex) { LodgePlugin.Log.LogWarning("Using numbered housing dining set: "+ex.Message); }
            // Make the domain saveable before any optional artwork is requested.
            PlaceLocation("table","72045d288d4f29d42a23d8a7333273a2",2.45f,0,8.82f,180,SetTable);
            PlaceLocation("Ground cabinet","086552ff91af7e04193b773089c1c558",-2.65f,0,.82f,180,null,.82f);
            PlaceLocation("Attic cabinet","086552ff91af7e04193b773089c1c558",-.62f,Deck,.82f,180,null,.82f);
            PlaceLocation("Alchemy station","93147b21bbbaef2489484e46abafdab6",-3f,0,5.7f,90,
                delegate(Location loc,Transform view){ Station(loc,view,Use.Alchemy); },.72f);
            PlaceProps();
            PlaceLocation("Forlorn double bed","7198079f34b2049469b7c1f9589a291c",-1.65f,Deck,8.47f,180,SetupBed);
            PlaceLocation("Equipment workbench","b1de26802f957da4bb56ae0df276f2f3",-1.65f,0,8.47f,90,
                delegate(Location loc,Transform v){ Station(loc,v,Use.Craft); });


        }
        void FindRegionalDiningSet(TemplatesProvider provider) {
            foreach(var item in provider.GetAllOfType<ItemTemplate>(TemplateTypeFlag.Regular)) {
                var attachment=item.GetComponent<ItemFurnitureAttachment>();
                if (!attachment || attachment.furnitureTemplateRef==null) continue;
                string name=item.ItemName ?? "";
                if (name.IndexOf("Forlorn",StringComparison.OrdinalIgnoreCase)<0) continue;
                foreach(string kind in new[]{"table","chair"}) {
                    if (regional.ContainsKey(kind) || name.IndexOf(kind,StringComparison.OrdinalIgnoreCase)<0) continue;
                    var t=attachment.furnitureTemplateRef.TryGet<LocationTemplate>();
                    if (t) regional[kind]=t;
                }
            }
        }
        bool seated;
        float tableEdge=7.6f;
        void PlaceLocation(string title,string guid,float x,float y,float z,float yaw,Action<Location,Transform> setup,float scale=1f) {
            try {
                LocationTemplate template;
                if (!regional.TryGetValue(title,out template))
                    template=new TemplateReference(guid).TryGet<LocationTemplate>();
                if(!template && title=="Alchemy station")
                    template=new TemplateReference("07acbb9ec60636444bc118517a4c6276").TryGet<LocationTemplate>();
                if (!template) { LodgePlugin.Log.LogWarning("Missing housing template "+title+" "+guid); return; }
                Quaternion rotation=parent.rotation*Quaternion.Euler(0,yaw,0);
                bool persistent=title=="table";
                const string tableName="Giant Nest dining table";
                var loc=persistent ? World.Any<Location>(delegate(Location l) {
                    var init=l.Initializer as RuntimeLocationInitializer;
                    return init!=null && init.OverridenLocationName==tableName && l.CurrentDomain==LodgeScene.Reference.Domain;
                }) : null;
                if(loc==null) loc=template.SpawnLocation(parent.TransformPoint(x,y,z),rotation,Vector3.one*scale,null,
                    persistent ? tableName : null,parent.gameObject.scene);
                else if(persistent) loc.MoveAndRotateTo(parent.TransformPoint(x,y,z),rotation,true);
                // Match FurnitureSlotBase.SpawnFurniture: the template is created once per scene visit.
                loc.MarkedNotSaved=!persistent;
                if(persistent) LodgePlugin.Log.LogInfo("Persistent table "+loc.ID+" in "+loc.CurrentDomain.FullName);
                else locations.Add(loc);
                LodgePlugin.Log.LogInfo("Lodge "+title+": "+template.name);
                loc.OnVisualLoaded(delegate(Transform view) {
                    if (!parent || !view || loc.HasBeenDiscarded) return;
                    if(!locationViews.Contains(view)) locationViews.Add(view);
                    LodgePlugin.Log.LogInfo(title+" rotation in room "+(Quaternion.Inverse(parent.rotation)*view.rotation).eulerAngles.ToString("F1"));
                    try {
                        // Model pivots may be on a corner. Align the native footprint with its assigned bay.
                        Bounds bounds;
                        if (NativeBounds.Local(view,out bounds)) {
                            Vector3 baseCenter=view.TransformPoint(new Vector3(bounds.center.x,bounds.min.y,bounds.center.z));
                            Vector3 center=new Vector3(x,y,z);
                            // Compute the rotated footprint in lodge space, including prefab scale.
                            var matrix=parent.worldToLocalMatrix*view.localToWorldMatrix;
                            Vector3 ex=matrix.MultiplyVector(Vector3.right*bounds.extents.x);
                            Vector3 ey=matrix.MultiplyVector(Vector3.up*bounds.extents.y);
                            Vector3 ez=matrix.MultiplyVector(Vector3.forward*bounds.extents.z);
                            float hw=Mathf.Abs(ex.x)+Mathf.Abs(ey.x)+Mathf.Abs(ez.x);
                            float hd=Mathf.Abs(ex.z)+Mathf.Abs(ey.z)+Mathf.Abs(ez.z);
                            if(title=="chair") center.z=Mathf.Min(center.z,tableEdge-hd-.18f);
                            if(hw<3.85f && hd<4.85f) {
                                center.x=Mathf.Clamp(center.x,-3.85f+hw,3.85f-hw);
                                center.z=Mathf.Clamp(center.z,.15f+hd,9.85f-hd);
                            }
                            if(persistent) tableEdge=center.z-hd;
                            LodgePlugin.Log.LogInfo(title+" rotated footprint "+(2*hw)+" x "+(2*hd)+" at "+center.ToString("F2"));
                            Vector3 delta=parent.TransformPoint(center)-baseCenter;
                            if(title!="Alchemy station" && delta.sqrMagnitude>.0025f && delta.sqrMagnitude<16f)
                                loc.MoveAndRotateTo(loc.Coords+delta,loc.Rotation,true);
                            LodgePlugin.Log.LogInfo(title+" local bounds "+bounds.size.ToString("F2"));
                        }
                        editor.RegisterLocation(title,template.GUID,loc,view);
                        if (setup!=null) setup(loc,view);
                    } catch(Exception ex) { LodgePlugin.Log.LogError("Configuring "+title+": "+ex); }
                });
            } catch(Exception ex) { LodgePlugin.Log.LogError("Lodge "+title+": "+ex); }
        }
        void SetupBed(Location location,Transform visual) {
            var element=location.TryGetElement<BedElement>();
            var source=element!=null ? (BedAttachment)HarmonyLib.AccessTools.Field(typeof(BedElement),"_spec").GetValue(element) : null;
            // The original attachment lives on a shared template. Give only this bed its own spec.
            var spec=parent.gameObject.AddComponent<BedAttachment>();
            spec.label=source && source.label!=null ? source.label : (LocString)"Sleep";
            spec.statusToAdd=new TemplateReference("6bdf1dad62342b34e96747854e5448f6");
            spec.statusToRemove=source && source.statusToRemove!=null ? source.statusToRemove : new TemplateReference();
            spec.statusToAddOnRejuvenation=source && source.statusToAddOnRejuvenation!=null ?
                source.statusToAddOnRejuvenation : new TemplateReference();
            if (source) {
                if(source.statusToAddDuration>0) spec.statusToAddDuration=source.statusToAddDuration;
                spec.statusToAddOnRejuvenationDuration=source.statusToAddOnRejuvenationDuration;
            }
            bool newElement=element==null;
            if(newElement) element=new BedElement();
            element.InitFromAttachment(spec,false);
            if(newElement) location.AddElement(element);
            location.SetInteractability(LocationInteractability.Active);
            // A housing decoration can have no vanilla use collider. Fit one to the bed in that case.
            if (!HasNativeTarget(visual)) {
                var target=InteractionSurface(visual,"Bed use",new Vector3(1.7f,.68f,2.1f));
                LodgeUse.Bind(target,"Forlorn double bed","Sleep",delegate(Hero hero) {
                    ((Awaken.TG.Main.Locations.Actions.IHeroAction)element).StartInteraction(hero,location);
                });
            }
        }
        void Station(Location location,Transform visual,Use use) {
            location.SetInteractability(LocationInteractability.Active);
            var action=location.TryGetElement<StartCraftingAction>();
            if(use==Use.Craft) EquipmentAction=ownEquipment=action;
            if(action!=null && HasNativeTarget(visual)) return;
            var target=InteractionSurface(visual,use+" use",new Vector3(1.5f,1.0f,.75f));
            LodgeUse.Bind(target,location.DisplayName,"Use",delegate(Hero hero) {
                string error=LodgeServices.Activate(use,hero,action);
                if(error!=null) LodgePlugin.Log.LogWarning(error);
            });
        }
        static bool HasNativeTarget(Transform view) {
            foreach(var c in view.GetComponentsInChildren<Collider>(true))
                if(c.enabled && c.gameObject.activeInHierarchy && c.CompareTag("InteractionObject")) return true;
            return false;
        }
        // Add a small skin around the physical bounds so that the visible surface gets the hit.
        static GameObject InteractionSurface(Transform visual,string label,Vector3 fallback) {
            var obj=new GameObject(label); obj.transform.SetParent(visual,false);
            Bounds bounds;
            if (!NativeBounds.Local(visual,out bounds)) bounds=new Bounds(Vector3.up*fallback.y*.5f,fallback);
            var trigger=obj.AddComponent<BoxCollider>();
            trigger.center=bounds.center; trigger.size=bounds.size+Vector3.one*.055f;
            return obj;
        }
        void PlaceProps() {
            HearthSurround();
            // The lit interior fire, wood and cauldron are shipped game assets. Two small beds
            // of coals share one long cooking area, with the axis aligned to the entrance.
            Prop("3b7a2ccadd7bff24588a426a3f19d325","Prop_Item_Fireplace_Wood_01",-.15f,0,4.45f,0,1.25f,1.45f);
            Prop("6142d90b6468f2844b3233d9b09d851c","Prop_Item_Fireplace_Wood_02",-.15f,0,5.64f,180,1.25f,1.4f);
            Prop("47147a42172ddc5429c402bc206ee16a","Light_Int_Bonfire_01_Lit",-.15f,.05f,4.50f,0,1.22f,1.35f);
            Prop("ae2aa49966f976146b5ddbdb068c6027","VFX_Fire_NoSmoke",-.15f,.14f,5.52f,0,0,0);
            Prop("4e7eef9359a092e4696d4dc25c5d46ef","Prefab_Prop_Fireplace_Cauldron_01",-.15f,.566f,5.37f,0,1.32f,1.54f,UsePot);
            Prop("fa2717552811b084bb49c2db2c9d9bc8","Prefab_Furniture_Forlorn_Shelf_01",-3.28f,0,2.05f,270,.83f,1.25f);
            Prop("f2e4b2e86f6231a44b17ce140d14b9df","Housing_Visual_KitchenRack_01",-3.77f,1.36f,4.92f,90,.40f,1.35f);
            // A low dresser against the gable leaves the stair landing and central aisle open.
            Prop("e1d33ae542b19264988a1098a0e79403","Housing_Visual_RugSet_08",-.30f,Deck+.018f,5.95f,0,2.1f,2.45f);
            MeshPiece("9d259e35352d2984b89bea8dd754cadc","Mesh_Prop_Barrel_01",
                "2c2ee4094d91c584f8b2c48d72bdcecd","Mat_Prop_Barrel_01",new Vector3(-3.12f,Deck+.38f,1.8f),
                new Vector3(.84f,.84f,1.26f),new Vector3(90,0,0),false,null);
            SmallTable(.28f,Deck,8.8f,delegate(Transform top) {
                MeshPiece("8d5b8bb475203bd44a6a0867b3174b9f","Mesh_Candle_Small_01",
                    "bf07a589662387f4ca9a7b61ce223183","Mat_Prop_Candles_01",Top(top),
                    new Vector3(.14f,.28f,.14f),Vector3.zero,false,delegate(Transform candle) {
                        var wick=new GameObject("Candlelight"); wick.transform.SetParent(parent,false);
                        wick.transform.localPosition=Top(candle);
                        wick.transform.SetParent(candle,true);
                        candle.SetParent(top,true);
                        var light=wick.AddComponent<Light>();
                        if(!wick.GetComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>())
                            wick.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
                        light.type=LightType.Point; light.range=2.3f; light.color=new Color(1,.61f,.3f);
                        light.lightUnit=UnityEngine.Rendering.LightUnit.Lumen; light.intensity=36f;
                        art.Get<GameObject>("ae2aa49966f976146b5ddbdb068c6027","VFX_Fire_NoSmoke",delegate(GameObject prefab) {
                            if(!wick) return;
                            var flame=Object.Instantiate(prefab,wick.transform,false);
                            flame.transform.localPosition=Vector3.zero; flame.transform.localScale=Vector3.one*.055f;
                        });
                    });
            });
            Prop("18f87c640f5e585468991d79565ed544","Prefab_prop_Item_SmallSack",-3.31f,0,8.87f,35,.56f,.55f);
            Prop("df4ba7ff9a8901b45af198d408fcccef","SM_Crate_01",3.22f,Deck,1.04f,0,.84f,.8f);
            Prop("e5bfa9db91ce56049973958831f5c3d0","Housing_Visual_WallCloth_01",.47f,1.2f,9.88f,180,1.21f,.24f);
        }
        Vector3 Top(Transform item) {
            Bounds b;
            if(!NativeBounds.Local(item,out b)) throw new InvalidOperationException("Missing surface bounds: "+item.name);
            return parent.InverseTransformPoint(item.TransformPoint(new Vector3(b.center.x,b.max.y,b.center.z)));
        }
        void SmallTable(float x,float y,float z,Action<Transform> setup) {
            MeshPiece("0bddf7c5d3d6fe442add92c759b1bccb","Mesh_Prop_SmallTable_02",
                "0c9921881fb382d489e9541bd19a5b20","Mat_Prop_Table_01",new Vector3(x,y,z),
                new Vector3(.96f,.86f,.84f),Vector3.zero,true,setup);
        }
        void SetTable(Location table,Transform view) {
            if(!seated) {
                seated=true;
                PlaceLocation("chair","50b67996a0ff62c46bd9e7b3bb670815",2.42f,0,tableEdge-.85f,0,null);
            }
            Vector3 top=Top(view);
            Food(view,"Bread","043e6703743268c40b59fd7468f0d99a","082f0df75e119fc4094e3c7e353c5b2b","Prefab_Prop_Bread_01",SurfacePoint(view,top+Vector3.left*.25f));
            Food(view,"Cheese","5198069aa8dd7964c82e5d391697755b","75f7c3dc5ed31f447b70cf1f095bc5f9","Prefab_Prop_Dairy_Cheese_02Piece",SurfacePoint(view,top+Vector3.right*.23f));
        }
        Vector3 SurfacePoint(Transform table,Vector3 estimate) {
            Physics.SyncTransforms();
            var ray=new Ray(parent.TransformPoint(estimate)+Vector3.up*.5f,Vector3.down);
            float nearest=float.PositiveInfinity;
            foreach(var c in table.GetComponentsInChildren<Collider>()) {
                RaycastHit hit;
                if(c.enabled && !c.isTrigger && c.Raycast(ray,out hit,2f) && hit.distance<nearest) {
                    nearest=hit.distance; estimate=parent.InverseTransformPoint(hit.point);
                }
            }
            return estimate;
        }
        void Food(Transform table,string label,string itemGuid,string modelGuid,string modelName,Vector3 p) {
            var facts=World.Services.Get<Awaken.TG.Main.Memories.GameplayMemory>().Context("GiantNestLodge.Table");
            var template=new TemplateReference(itemGuid).TryGet<ItemTemplate>();
            if(!template || facts.Get<bool>(label,false)) return;
            Prop(modelGuid,modelName,p.x,p.y,p.z,18,.37f,.32f,delegate(Transform food) {
                food.parent.SetParent(table,true);
                var target=InteractionSurface(food,label,Vector3.one*.2f);
                LodgeUse.Bind(target,label,"Take",delegate(Hero h) {
                    if(facts.Get<bool>(label,false)) return;
                    if(h.HeroItems.Add(new Item(template,1))==null) return;
                    facts.Set(label,true); food.gameObject.SetActive(false);
                });
                target.GetComponent<LodgeUse>().hideWithProp=true;
            });
        }
        // Fit native mesh bounds AFTER rotation. The collider uses the very same mesh bounds.
        void MeshPiece(string meshId,string meshName,string matId,string matName,Vector3 basePoint,
                       Vector3 bay,Vector3 angles,bool wide,Action<Transform> setup) {
            art.MeshAsset(meshId,meshName,delegate(Mesh mesh) {
                art.Get<Material>(matId,matName,delegate(Material mat) {
                    if(!parent) return;
                    var g=new GameObject(meshName); var t=g.transform; t.SetParent(parent,false);
                    if(wide && mesh.bounds.size.z>mesh.bounds.size.x) angles.y+=90;
                    t.localRotation=Quaternion.Euler(angles);
                    g.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var materials=new Material[Mathf.Max(1,mesh.subMeshCount)];
                    for(int i=0;i<materials.Length;i++) materials[i]=mat;
                    var renderer=g.AddComponent<MeshRenderer>(); renderer.sharedMaterials=materials;
                    var collider=g.AddComponent<BoxCollider>(); collider.center=mesh.bounds.center; collider.size=mesh.bounds.size;
                    var relative=Matrix4x4.Rotate(t.localRotation);
                    Bounds b=new Bounds(relative.MultiplyPoint3x4(mesh.bounds.center),Vector3.zero);
                    for(int i=0;i<8;i++) b.Encapsulate(relative.MultiplyPoint3x4(new Vector3(
                        (i&1)==0?mesh.bounds.min.x:mesh.bounds.max.x,(i&2)==0?mesh.bounds.min.y:mesh.bounds.max.y,
                        (i&4)==0?mesh.bounds.min.z:mesh.bounds.max.z)));
                    float factor=Mathf.Min(bay.x/Mathf.Max(.001f,b.size.x),bay.y/Mathf.Max(.001f,b.size.y),bay.z/Mathf.Max(.001f,b.size.z));
                    t.localScale=Vector3.one*factor;
                    t.localPosition=basePoint-new Vector3(b.center.x,b.min.y,b.center.z)*factor;
                    if(meshName=="Mesh_Prop_Barrel_01" && cask) t.SetParent(cask,true);
                    editor.RegisterMesh(t,meshId,meshName,matId,matName);
                    if(setup!=null) setup(t);
                });
            });
        }
        void HearthSurround() {
            // Use the shipping fireplace mesh and its matching material, retaining its UVs.
            art.MeshAsset("1433aee19798dce4ba706e04c115bc18","Mesh_Prop_Fireplace_01",delegate(Mesh mesh) {
                art.Get<Material>("33e12ddadf72d3e4e946ed35149cb536","Mat_Prop_Fireplace_01",delegate(Material material) {
                    if(!parent) return;
                    var frame=new GameObject("Native hearth surround");
                    frame.transform.SetParent(parent,false);
                    var b=mesh.bounds;
                    bool turn=b.size.x>b.size.z;
                    Quaternion yaw=Quaternion.Euler(0,turn ? 90 : 0,0);
                    float width=turn ? b.size.z : b.size.x, length=turn ? b.size.x : b.size.z;
                    if(width<.01f || length<.01f) { Object.Destroy(frame); return; }
                    // A low, oblong floor hearth under the full attic.
                    frame.transform.localScale=turn ? new Vector3(2.9f/length,.32f/Mathf.Max(.01f,b.size.y),1.35f/width)
                        : new Vector3(1.35f/width,.32f/Mathf.Max(.01f,b.size.y),2.9f/length);
                    frame.transform.localRotation=yaw;
                    frame.transform.localPosition=new Vector3(-.15f,.015f,4.96f)-
                        yaw*Vector3.Scale(new Vector3(b.center.x,b.min.y,b.center.z),frame.transform.localScale);
                    frame.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var mats=new Material[Mathf.Max(1,mesh.subMeshCount)];
                    for(int i=0;i<mats.Length;i++) mats[i]=material;
                    frame.AddComponent<MeshRenderer>().sharedMaterials=mats;
                    if(hearth) frame.transform.SetParent(hearth,true);
                    editor.RegisterMesh(frame.transform,"1433aee19798dce4ba706e04c115bc18");
                });
            });
        }
        void UsePot(Transform view) {
            LodgeUse.Bind(InteractionSurface(view,"Cauldron use",new Vector3(.7f,.9f,.7f)),"Hearth cauldron","Cook",
                delegate(Hero h) { var message=LodgeServices.Activate(Use.Cook,h,null); if(message!=null) LodgePlugin.Log.LogWarning(message); });
        }
        // Use only native render geometry. Neither an item prefab nor a container model
        // is instantiated. There is one hero storage action for the lifetime of the room.
        internal void BuildStash(GameObject shell) {
            var anchor=new GameObject("Player stash");
            anchor.transform.SetParent(parent,false);
            anchor.transform.localPosition=new Vector3(2.56f,0,1.06f);
            // An older layout may hide the fallback after the native chest loads.
            // Keep the functional placement independent of that saved visibility.
            shell.transform.SetParent(anchor.transform,true);
            editor.RegisterStash(anchor.transform);
            var body=new GameObject("Item_Chest_01(Clone)");
            body.transform.SetParent(anchor.transform,false);
            body.transform.localRotation=Quaternion.Euler(0,180,0);
            var solid=body.AddComponent<BoxCollider>();
            solid.size=new Vector3(1.6f,.86f,.88f);solid.center=Vector3.up*.43f;
            var prompt=new GameObject("Stash use"); prompt.transform.SetParent(body.transform,false);
            var skin=prompt.AddComponent<BoxCollider>(); skin.center=solid.center; skin.size=solid.size+Vector3.one*.055f;
            LodgeUse.Bind(prompt,"Stash","Interact",delegate(Hero hero){hero.Storage.Open();});
            prompt.GetComponent<LodgeUse>().aimBounds=skin;
            prompt.GetComponent<Awaken.TG.Main.Heroes.Interactions.InteractionObject>().extendRaycast=false;
            // Keep the same raycast behaviour as the other verified LodgeUse targets.
            const string chestMesh="921567e0cb7477d4eb60de2c47a78cbc";
            const string stashMat="52a1e1c90e787bf4dab195b71695fac8";
            Action<string> warn=why=>LodgePlugin.Log.LogWarning("Native stash unavailable; shared stash remains accessible. "+why);
            art.Get<Material>(stashMat,"Mat_Prop_Chest_03_Stash",delegate(Material mat) {
                if(!body) return;
                var holder=new GameObject("Chest 03 · stash finish"); holder.SetActive(false);
                holder.transform.SetParent(body.transform,false);
                var visual=holder.AddComponent<StashVisual>();
                Action publish=delegate {
                    if(!holder) return;
                    Bounds b;
                    if(!NativeBounds.Local(holder.transform,out b) || Mathf.Min(b.size.x,b.size.y,b.size.z)<.001f) {
                        Object.Destroy(holder);warn("No usable chest geometry.");return;
                    }
                    float factor=Mathf.Min(1.8f/b.size.x,1.02f/b.size.z);
                    holder.transform.localScale=Vector3.one*factor;
                    holder.transform.localPosition=-new Vector3(b.center.x,b.min.y,b.center.z)*factor;
                    solid.center=Vector3.up*b.extents.y*factor;solid.size=b.size*factor;
                    skin.center=solid.center;skin.size=solid.size+Vector3.one*.055f;
                    foreach(var old in stashFallback) if(old) {
                        var r=old.GetComponent<MeshRenderer>();if(r) r.forceRenderingOff=true;
                    }
                    var meshes=holder.GetComponentsInChildren<MeshFilter>(true);
                    var names=new List<string>();
                    int matches=0;
                    foreach(var f in meshes) {
                        if(!f.sharedMesh) continue;
                        string name=f.sharedMesh.name; names.Add(f.name+"/"+name);
                        if(name=="Mesh_Prop_Chest_03_LOD0" || name=="Mesh_Prop_Chest_03") {
                            visual.legacyBody=f.GetComponent<MeshRenderer>();matches++;
                        }
                    }
                    if(matches!=1) visual.legacyBody=null;
                    visual.ready=true;
                    LodgePlugin.Log.LogInfo("Stash geometry (authored pose): "+string.Join(", ",names.ToArray()));
                    holder.SetActive(true); visual.solid=solid; visual.prompt=skin; visual.Fit(); Physics.SyncTransforms();
                    LodgePlugin.Log.LogInfo("Shared stash visual: "+holder.GetComponentsInChildren<MeshFilter>().Length+" native mesh parts / "+mat.name);
                };
                Action raw=delegate {
                    Action<Mesh> apply=delegate(Mesh mesh){if(holder){StashSurface(holder,mesh,mat);publish();}};
                    editor.Models.Mesh(chestMesh,"Mesh_Prop_Chest_03_LOD0",-1,-1,apply,delegate(string first){
                        editor.Models.Mesh(chestMesh,"Mesh_Prop_Chest_03",-1,-1,apply,delegate(string why){
                            if(holder) Object.Destroy(holder); warn(first+" "+why);
                        });
                    });
                };
                // Start with the complete FBX transform hierarchy, before the item wrapper
                // or the single-body fallback. A mesh subasset alone carries no hinge transform.
                var chestSources=new List<string>();
                var provider=World.Services==null ? null : World.Services.TryGet<TemplatesProvider>(false);
                if(provider!=null && provider.AllLoaded) foreach(var template in provider.GetAllOfType<LocationTemplate>(TemplateTypeFlag.Regular)) {
                    if(chestSources.Count>=3) break;
                    if(!template || !template.GetComponentInChildren<Awaken.TG.Main.Heroes.Storage.HeroStorageAttachment>(true)) continue;
                    var spec=template.GetComponent<LocationSpec>();
                    if(!spec || spec.PrefabReference==null) continue;
                    string key=spec.PrefabReference.RuntimeKey;
                    if(!string.IsNullOrEmpty(key) && !chestSources.Contains(key)) chestSources.Add(key);
                }
                int canonicalCount=chestSources.Count;
                chestSources.AddRange(new[]{chestMesh,"de414e49fdd81884f9c69da1ceb0e9b2","08836f701cdb0df4c90caabe4c2b48f4"});
                int sourceIndex=0;
                Action buildNext=null;
                buildNext=delegate {
                    if(!holder) return;
                    if(sourceIndex==chestSources.Count) {raw();return;}
                    string guid=chestSources[sourceIndex++];
                    editor.Models.Model(guid,delegate(GameObject source){
                    if(!holder) return;
                    if(!source) {buildNext();return;}
                    if(sourceIndex<=canonicalCount) {
                        // A storage location may own more than the chest itself. Require a
                        // named Chest 03 subtree before accepting its visual components.
                        Transform dedicated=null;
                        foreach(var candidate in source.GetComponentsInChildren<Transform>(true)) {
                            if(candidate.name.IndexOf("Chest_03",StringComparison.OrdinalIgnoreCase)<0 ||
                                candidate.GetComponentsInChildren<Renderer>(true).Length+
                                candidate.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true).Length<2) continue;
                            dedicated=candidate;break;
                        }
                        if(!dedicated) {buildNext();return;}
                        source=dedicated.gameObject;
                    }
                    // Preserve authored rotations, coherent lid/body placement and scale.
                    // Build only visual nodes. Reject partial asynchronous reconstructions.
                    var lower=new HashSet<Renderer>();
                    foreach(var group in source.GetComponentsInChildren<LODGroup>(true)) {
                        var lods=group.GetLODs();
                        for(int l=1;l<lods.Length;l++) foreach(var r in lods[l].renderers) lower.Add(r);
                        if(lods.Length>0) foreach(var r in lods[0].renderers) lower.Remove(r);
                    }
                    var parts=new Dictionary<Transform,Mesh>();
                    var pendingParts=new Dictionary<Transform,string>();
                    var offsets=new Dictionary<Transform,Matrix4x4>();
                    foreach(var f in source.GetComponentsInChildren<MeshFilter>(true)) {
                        var r=f.GetComponent<MeshRenderer>(); var mesh=f.sharedMesh;
                        if(!r || !mesh || lower.Contains(r) || !ChestPart(mesh.name)) continue;
                        parts[f.transform]=mesh;
                    }
                    foreach(var r in source.GetComponentsInChildren<SkinnedMeshRenderer>(true)) {
                        if(r.sharedMesh && !lower.Contains(r) && ChestPart(r.sharedMesh.name)) {
                            var baked=new Mesh();
                            r.BakeMesh(baked);
                            if(baked.vertexCount>0) { baked.name=r.sharedMesh.name; stashBakes.Add(baked); parts[r.transform]=baked; }
                            else Object.Destroy(baked);
                        }
                    }
                    foreach(var d in source.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) {
                        if(parts.ContainsKey(d.transform) || d.MeshReference==null || !ChestPart(d.name) ||
                            (d.LodMask>0 && (d.LodMask&1)==0)) continue;
                        pendingParts[d.transform]=Convert.ToString(d.MeshReference.RuntimeKey);
                        offsets[d.transform]=d.transform.worldToLocalMatrix*(Matrix4x4)d.LocalToWorld;
                    }
                    int pending=pendingParts.Count;bool missing=false;
                    Action commit=delegate {
                        if(!holder) return;
                        if(parts.Count==0 || missing) {buildNext();return;}
                        Action render=delegate {
                        if(!holder) return;
                        var copies=new Dictionary<Transform,Transform>();
                        copies[source.transform]=holder.transform;
                        foreach(var part in parts) {
                            var node=StashNode(part.Key,copies);
                            Matrix4x4 offset;
                            if(offsets.TryGetValue(part.Key,out offset) && !offset.isIdentity) {
                                var geometry=new GameObject("Native mesh offset").transform;
                                geometry.SetParent(node,false);
                                geometry.localPosition=offset.MultiplyPoint3x4(Vector3.zero);
                                geometry.localRotation=offset.rotation;
                                geometry.localScale=offset.lossyScale;
                                node=geometry;
                            }
                            StashSurface(node.gameObject,part.Value,mat);
                        }
                        publish();
                        };
                        if(parts.Count==1 && sourceIndex<chestSources.Count) {
                            raw=render;buildNext();return;
                        }
                        render();
                    };
                    if(pending==0) {commit();return;}
                    foreach(var entry in pendingParts) {
                        var node=entry.Key;
                        editor.Models.Try<Mesh>(entry.Value,delegate(Mesh mesh) {
                            if(!holder) return;
                            if(mesh) parts[node]=mesh; else missing=true;
                            if(--pending==0) commit();
                        });
                    }
                });
                };
                buildNext();
            },warn);
        }
        static bool ChestPart(string name) {
            int lod=name.IndexOf("_LOD",StringComparison.OrdinalIgnoreCase);
            return (lod<0 || name.Substring(lod).StartsWith("_LOD0",StringComparison.OrdinalIgnoreCase)) &&
                name.IndexOf("collider",StringComparison.OrdinalIgnoreCase)<0 &&
                !name.StartsWith("UCX_",StringComparison.OrdinalIgnoreCase);
        }
        static Transform StashNode(Transform original,Dictionary<Transform,Transform> copies) {
            Transform node;
            if(copies.TryGetValue(original,out node)) return node;
            node=new GameObject(original.name).transform;
            node.SetParent(StashNode(original.parent,copies),false);
            node.localPosition=original.localPosition;node.localRotation=original.localRotation;node.localScale=original.localScale;
            copies.Add(original,node);return node;
        }
        static void StashSurface(GameObject obj,Mesh mesh,Material mat) {
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var slots=new Material[mesh.subMeshCount];
            for(int i=0;i<slots.Length;i++) slots[i]=mat;
            obj.AddComponent<MeshRenderer>().sharedMaterials=slots;
        }
        void Prop(string guid,string name,float x,float y,float z,float angle,float width,float depth,
                  Action<Transform> setup=null) {
            art.Get<GameObject>(guid,name,delegate(GameObject prefab) {
                if (!parent) return;
                // Place the inactive anchor first: ECS-backed renderers see the final transform on enable.
                var anchor=new GameObject(name); anchor.SetActive(false); anchor.transform.SetParent(parent,false);
                anchor.transform.localPosition=new Vector3(x,y,z);
                var body=Object.Instantiate(prefab,anchor.transform,false);
                body.transform.localPosition=Vector3.zero;
                Quaternion authored=prefab.transform.localRotation;
                bool usePrefabAxes=name=="Prefab_Furniture_Forlorn_Cabinet_01" || name.StartsWith("Prop_Alch_",StringComparison.Ordinal);
                body.transform.localRotation=Quaternion.Euler(0,angle,0)*(usePrefabAxes ? authored : Quaternion.identity);
                if(usePrefabAxes) LodgePlugin.Log.LogInfo(name+" authored rotation "+authored.eulerAngles.ToString("F1")+
                    ", placed up "+(body.transform.localRotation*Vector3.up).ToString("F2"));
                Bounds bounds;
                if (width>0 && NativeBounds.Local(anchor.transform,out bounds)) {
                    float factor=Mathf.Min(1f,width/Mathf.Max(.01f,bounds.size.x),depth/Mathf.Max(.01f,bounds.size.z));
                    body.transform.localScale*=factor;
                    body.transform.localPosition-=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z)*factor;
                }
                if(hearth && (name.StartsWith("Prop_Item_Fireplace_",StringComparison.Ordinal) || name=="Light_Int_Bonfire_01_Lit" ||
                    name=="VFX_Fire_NoSmoke" || name=="Prefab_Prop_Fireplace_Cauldron_01")) anchor.transform.SetParent(hearth,true);
                LodgeRendering.Prepare(body);
                anchor.SetActive(true);
                editor.RegisterProp(anchor.transform,body.transform,prefab,guid,setup==null);
                if (setup!=null) setup(body.transform);
            });
        }
        readonly List<Mesh> stashBakes=new List<Mesh>();
        public void Dispose() {
            foreach(var mesh in stashBakes) if(mesh) Object.Destroy(mesh); stashBakes.Clear();
            if (ReferenceEquals(EquipmentAction,ownEquipment)) EquipmentAction=null;
            foreach (var loc in locations) if(loc!=null && !loc.HasBeenDiscarded) loc.Discard();
            locations.Clear();
        }
    }
    static class NativeBounds {
        // Read authored local bounds even while an instance is inactive. An inactive collider's
        // world bounds are empty; geometry-less ECS prefabs usually have authored box colliders.
        internal static bool Local(Transform root,out Bounds result) {
            result=new Bounds(); bool any=false;
            foreach(var mesh in root.GetComponentsInChildren<MeshFilter>(true))
                if(mesh.sharedMesh) Include(root,mesh.transform,mesh.sharedMesh.bounds,ref result,ref any);
            foreach(var box in root.GetComponentsInChildren<BoxCollider>(true))
                if(!box.isTrigger) Include(root,box.transform,new Bounds(box.center,box.size),ref result,ref any);
            foreach(var c in root.GetComponentsInChildren<MeshCollider>(true))
                if(!c.isTrigger && c.sharedMesh) Include(root,c.transform,c.sharedMesh.bounds,ref result,ref any);
            if(!any) foreach(var box in root.GetComponentsInChildren<BoxCollider>(true))
                Include(root,box.transform,new Bounds(box.center,box.size),ref result,ref any);
            return any;
        }
        internal static void Include(Transform root,Transform part,Bounds b,ref Bounds total,ref bool any) {
            var relative=root.worldToLocalMatrix*part.localToWorldMatrix;
            for(int i=0;i<8;i++) {
                var corner=new Vector3((i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z);
                var pt=relative.MultiplyPoint3x4(corner);
                if(any) total.Encapsulate(pt); else { total=new Bounds(pt,Vector3.zero); any=true; }
            }
        }
    }
}
