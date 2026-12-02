using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace GiantNestLodge {
    public sealed partial class LodgePanel {
        string assetSearch="shelf",assetKind="All",lastFilter,recipeLabel="My extraction",limitX="0",rangeText="";
        readonly List<NativeRecord> matches=new List<NativeRecord>();
        int page,epoch,meshIndex,componentPage;
        NativeRecord record;
        GameObject model,preview;
        NativeModels browsing;
        string sourceMaterials="",availability="";
        Outcome assetOutcome;
        bool discovering;
        readonly Dictionary<Mesh,string> meshSources=new Dictionary<Mesh,string>();
        string[] residentMatches=new string[0];
        string[] savedNames=new string[0];
        Mesh chosenMesh;
        readonly List<Mesh> candidates=new List<Mesh>();
        
        readonly Dictionary<Mesh,string[]> nativeSlots=new Dictionary<Mesh,string[]>();
        readonly Dictionary<int,string> meshOverrides=new Dictionary<int,string>();
        int editSlot,extractSub;
        bool assetDetails,advancedExtraction;
        string meshOverride="";
        void Remember(Mesh m,string[] values) {
            if(!m || values.Length!=m.subMeshCount) return;
            string[] existing;
            if(nativeSlots.TryGetValue(m,out existing)) {
                for(int i=0;i<values.Length;i++) if(LodgeEditor.IsGuid(values[i])) {
                    if(existing[i]==null) existing[i]=values[i];
                    else if(existing[i]!=values[i]) existing[i]=""; // conflicting verified sources
                }
            } else nativeSlots.Add(m,(string[])values.Clone());
        }
        readonly Dictionary<string,string[]> linkedFinishes=new Dictionary<string,string[]>();
        static string FinishKey(string guid,Mesh m) {return guid+"/"+m.name+"/"+m.vertexCount+"/"+m.subMeshCount;}
        void SourceBindings(GameObject prefab,NativeRecord identity) {
            if(!prefab || record!=identity) return;
            foreach(var r in prefab.GetComponentsInChildren<Renderer>(true)) {
                var skin=r as SkinnedMeshRenderer;
                var filter=r is MeshRenderer ? r.GetComponent<MeshFilter>() : null;
                var mesh=skin ? skin.sharedMesh : filter ? filter.sharedMesh : null;
                if(!mesh || NativeModels.IsCollisionMesh(mesh.name)) continue;
                var materials=r.sharedMaterials; var keys=new string[materials.Length];
                for(int i=0;i<keys.Length;i++) {
                    int slot=i; var m=materials[i]; if(!m || m.name=="DefaultHDMaterial") continue;
                    var matches=NativeLibrary.Rows.FindAll(k=>k.kind=="Material" && k.name==m.name);
                    if(matches.Count!=1) continue;
                    var row=matches[0]; browsing.Try<Material>(row.guid,delegate(Material resolved) {
                        if(this && record==identity && resolved==m) {keys[slot]=row.guid;Remember(mesh,keys);}
                    });
                }
            }
            foreach(var d in prefab.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) {
                if(d.MeshReference==null || d.MaterialReferences==null) continue;
                var keys=Array.ConvertAll(d.MaterialReferences,k=>k==null ? null : k.AssetGUID);
                string modelGuid=d.MeshReference.AssetGUID;
                browsing.Try<Mesh>(Convert.ToString(d.MeshReference.RuntimeKey),delegate(Mesh mesh){
                    if(this && record==identity && mesh && keys.Length==mesh.subMeshCount && !Array.Exists(keys,k=>!LodgeEditor.IsGuid(k))) {
                        Remember(mesh,keys);
                        var key=FinishKey(modelGuid,mesh); string[] prior;
                        if(!linkedFinishes.TryGetValue(key,out prior)) linkedFinishes[key]=keys;
                        else if(prior!=null && !System.Linq.Enumerable.SequenceEqual(prior,keys)) linkedFinishes[key]=null;
                    }
                });
            }
        }
        string NativeFinish(int slot) {
            string[] slots;
            if(chosenMesh && nativeSlots.TryGetValue(chosenMesh,out slots) && slots!=null && slot<slots.Length && slots[slot]!=null) return slots[slot]=="" ? null : slots[slot];
            if(chosenMesh && record!=null && !nativeSlots.ContainsKey(chosenMesh)) {
                string guid; if(!meshSources.TryGetValue(chosenMesh,out guid)) guid=record.guid;
                if(linkedFinishes.TryGetValue(FinishKey(guid,chosenMesh),out slots) && slots!=null && slot<slots.Length && slots[slot]!=null) return slots[slot]=="" ? null : slots[slot];
            }
            if(chosenMesh && chosenMesh.subMeshCount==1 && record!=null) {
                string source; if(!meshSources.TryGetValue(chosenMesh,out source)) source=record.guid;
                var recipe=Array.Find(LodgeAsset.Catalog,a=>a.guid==source && (a.name==chosenMesh.name || a.name+"_LOD0"==chosenMesh.name));
                if(recipe!=null) return recipe.material;
            }
            return null;
        }
        string[] DesignFinishes(int count,bool extraction,bool previewOnly=false) {
            var keys=new string[count];
            for(int i=0;i<count;i++) {
                int slot=extraction ? extractSub : i;
                if(!meshOverrides.TryGetValue(slot,out keys[i])) keys[i]=NativeFinish(slot);
                if(!previewOnly && !LodgeEditor.IsGuid(keys[i])) throw new InvalidOperationException("Choose a finish for slot "+slot+". Its native assignment could not be verified.");
            }
            return keys;
        }
        NativeGeometry geometry; MeshComponents components;
        readonly HashSet<int> included=new HashSet<int>();
        bool centerPivot;
        void ClearAsset() {
            epoch++; if(preview) Destroy(preview);
            if(browsing!=null) { browsing.Dispose(); browsing=null; }
            sourceMaterials=""; availability=""; subName="";residentMatches=new string[0];
            nativeSlots.Clear(); meshOverrides.Clear(); model=null; chosenMesh=null; geometry=null; components=null; meshSources.Clear(); candidates.Clear(); included.Clear(); record=null;
        }
        void Choose(NativeRecord row) {
            ClearAsset(); assetOutcome=Outcome.Info;record=row; message=""; picker=""; assetDetails=false;
            if(row.kind=="Material") {
                availability="Indexed · checking material"; browsing=new NativeModels();
                var session=browsing;
                Action<Material> report=delegate(Material mat) {
                    if(this && browsing==session) {rebuildGui=true;assetOutcome=mat ? Outcome.Success : Outcome.Unavailable;availability=mat ? "Resolved by native reference in this session" :
                        "Unavailable · "+session.Details(row.guid,typeof(Material))+" "+session.Details(row.path,typeof(Material));}
                };
                session.MaterialAsset(row.guid,report);
                return;
            }

            int token=epoch; browsing=new NativeModels(); browsing.InspectSource=go=>SourceBindings(go,row); availability="Resolving source…";
            browsing.Model(row.guid,delegate(GameObject loaded) {
                if(!this || token!=epoch) return;
                model=loaded; SourceBindings(loaded,row);
                browsing.Associated(row.guid,p=>SourceBindings(p,row));
                if(model) {
                    prefabReason="";
                    prefabAllowed=row.kind=="Prefab" && (LodgeAsset.Listed(row.guid) || LodgeEditor.IsDecoration(model,out prefabReason,true));
                    foreach(var f in model.GetComponentsInChildren<MeshFilter>(true))
                        if(f.sharedMesh && !NativeModels.IsCollisionMesh(f.sharedMesh.name) && !candidates.Contains(f.sharedMesh)) candidates.Add(f.sharedMesh);

                    foreach(var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if(skin.sharedMesh && !NativeModels.IsCollisionMesh(skin.sharedMesh.name) && !candidates.Contains(skin.sharedMesh)) candidates.Add(skin.sharedMesh);
                    var nativeMats=new SortedSet<string>(); foreach(var r in model.GetComponentsInChildren<Renderer>(true))
                        foreach(var m in r.sharedMaterials) if(m) nativeMats.Add(m.name);
                    foreach(var d in model.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true))
                        if(d.MaterialReferences!=null) foreach(var k in d.MaterialReferences) if(k!=null) nativeMats.Add(Convert.ToString(k.RuntimeKey));
                    foreach(var d in model.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true)) {
                        var reference=d.MeshReference;
                        if(reference==null || !LodgeEditor.IsGuid(reference.AssetGUID)) continue;
                        string meshGuid=reference.AssetGUID;
                        browsing.Try<Mesh>(Convert.ToString(reference.RuntimeKey),delegate(Mesh m) {
                            if(!this || record!=row || !m || NativeModels.IsCollisionMesh(m.name)) return;
                            rebuildGui=true;
                            if(!candidates.Contains(m)) candidates.Add(m); meshSources[m]=meshGuid;
                            if(!chosenMesh && (row.kind=="Prefab" || NativeModels.Matches(m,NativeModels.VisualName(row.guid,row.name),-1,-1))) SelectMesh(candidates.IndexOf(m));
                        });
                    }
                    if(!chosenMesh && candidates.Count>0) {
                        int named=candidates.FindIndex(m=>NativeModels.Matches(m,NativeModels.VisualName(row.guid,row.name),-1,-1));
                        if(named>=0 || row.kind=="Prefab") SelectMesh(Math.Max(named,0));
                    }
                    sourceMaterials=string.Join(", ",new List<string>(nativeMats).ToArray());
                    assetOutcome=Outcome.Success;availability="Resolved "+row.kind+" "+row.guid+" · "+model.name+" · "+browsing.Details(row.guid,typeof(GameObject));
                    SetMessage(availability,assetOutcome);
                    if(!chosenMesh && row.kind=="Model") {assetOutcome=Outcome.Info;availability="Source container found; resolving mesh"; LoadSubmesh(row,row.name,epoch);}
                } else {
                    // A model can be exposed only through a typed mesh or named subasset.
                    var source=NativeLibrary.CompanionMesh(row);
                    LoadSubmesh(source??row,source==null ? row.name : source.name,token);
                }
            });
        }
        string subName="",prefabReason=""; bool prefabAllowed;
        void LoadSubmesh(NativeRecord row,string name,int token) {
            var selectedRecord=record;
            browsing.Mesh(row.guid,name,-1,-1,delegate(Mesh m){
                if(!this || token!=epoch) return;
                meshSources[m]=row.guid; if(!candidates.Contains(m)) candidates.Add(m); SelectMesh(candidates.IndexOf(m)); assetOutcome=Outcome.Success;availability=(selectedRecord!=row ? "Prefab container unavailable · companion mesh " : "Resolved static mesh ")+m.name+" · source "+row.guid;
                SetMessage(availability,assetOutcome);
                browsing.Associated(row.guid,p=>SourceBindings(p,selectedRecord));
            },delegate(string why){if(this && token==epoch) { assetOutcome=Outcome.Unavailable;availability="Requested "+selectedRecord.kind+" "+selectedRecord.name+" ["+selectedRecord.guid+"]";
                if(selectedRecord!=row) availability+=" · "+browsing.Details(selectedRecord.guid,typeof(GameObject))+" · companion model "+row.guid;
                SetMessage(availability+" · "+why,assetOutcome); }});
        }
        void SelectMesh(int index) {
            rebuildGui=true;epoch++; if(preview) Destroy(preview); editSlot=0; extractSub=0; meshOverrides.Clear(); meshIndex=index; chosenMesh=candidates[index]; components=null; geometry=null;
            rangeText=""; componentPage=0; included.Clear(); subName=chosenMesh.name;
        }
        void StartRead() {
            int token=epoch;
            int selected=extractSub;
            NativeGeometry.Read(chosenMesh,delegate(NativeGeometry data) {
                if(!this || epoch!=token) return;
                data=data.Slice(chosenMesh,selected); var groups=new MeshComponents(data); geometry=data; components=groups;
                included.Clear(); componentPage=0; rangeText="";
                message=groups.parts.Count+" welded components. Select components or enter start,count pairs.";
            },delegate(string why){if(this && token==epoch) { SetMessage("Extraction: "+why,Outcome.Error); }});
        }
        MeshDesign CurrentDesign(bool previewOnly=false) {
            if(!chosenMesh || record==null) throw new InvalidOperationException("Resolve a source mesh first.");
            foreach(var other in candidates) if(other!=chosenMesh && other.name==chosenMesh.name && other.vertexCount==chosenMesh.vertexCount && other.subMeshCount==chosenMesh.subMeshCount)
                throw new InvalidOperationException("Two meshes in this model share the same signature.");
            string source; if(!meshSources.TryGetValue(chosenMesh,out source)) source=record.guid;
            var d=new MeshDesign{guid=source,name=chosenMesh.name,vertices=chosenMesh.vertexCount,submeshes=chosenMesh.subMeshCount,material=null};
            if(geometry!=null) {
                var runs=new List<int>();
                if(rangeText.Trim().Length>0) foreach(var field in rangeText.Split(new[]{',',' ',';'},StringSplitOptions.RemoveEmptyEntries))
                    runs.Add(int.Parse(field,System.Globalization.CultureInfo.InvariantCulture));
                d.ranges=runs.Count>0 ? runs.ToArray() : components.Ranges(included);
                if(d.ranges.Length==0) throw new InvalidOperationException("Select at least one component.");
                d.center=centerPivot; d.maxX=ReadNumber(limitX);
                d.indexHash=geometry.hash; d.vertexHash=MeshDesign.Hash(geometry.vertices);
            }
            d.finishes=DesignFinishes(d.ranges==null ? d.submeshes : 1,d.ranges!=null,previewOnly);
            d.sourceFinishes=new string[d.finishes.Length];
            for(int i=0;i<d.finishes.Length;i++) d.sourceFinishes[i]=NativeFinish(d.ranges==null ? i : extractSub);
            d.material=d.finishes[0];
            if(d.ranges!=null) d.selectedSubmesh=extractSub;
            if(!previewOnly) MeshDesign.Decode(d.Key()); return d;
        }
        Material diagnostic;
        Material Diagnostic() {
            if(diagnostic) return diagnostic;
            var shader=Shader.Find("HDRP/Unlit");
            if(!shader) shader=Shader.Find("Unlit/Color");
            if(!shader) shader=Shader.Find("HDRP/Lit");
            if(!shader) throw new InvalidOperationException("No compatible diagnostic shader is available.");
            diagnostic=new Material(shader){name="GNL temporary geometry preview",hideFlags=HideFlags.HideAndDontSave};
            foreach(var property in new[]{"_UnlitColor","_BaseColor","_Color"})
                if(diagnostic.HasProperty(property)) diagnostic.SetColor(property,new Color(.64f,.69f,.72f));
            return diagnostic;
        }
        void PreviewMesh(MeshDesign d) {
            if(preview) Destroy(preview);
            int token=++epoch;
            var slots=new Material[d.finishes.Length];
            var fallback=Diagnostic();
            for(int i=0;i<slots.Length;i++) slots[i]=fallback;
            Mesh m=chosenMesh; bool owned=d.ranges!=null;
            if(owned) m=geometry.Extract("Extraction preview",d.ranges,d.maxX,d.center,0,0);
            var camera=LodgePicking.CameraForView(); if(!camera) { if(owned) Destroy(m); return; }
            preview=new GameObject("Lodge mesh preview");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(preview,shown.Scene);
            preview.AddComponent<MeshFilter>().sharedMesh=m;
            if(owned) preview.AddComponent<LodgeMeshOwner>().owned=m;

            preview.AddComponent<MeshRenderer>().sharedMaterials=slots;
            float scale=1f/Mathf.Max(.02f,m.bounds.size.magnitude);
            preview.transform.localScale=Vector3.one*scale;
            preview.transform.position=camera.transform.position+camera.transform.forward*2.5f-m.bounds.center*scale;
            var renderer=preview.GetComponent<MeshRenderer>();
            for(int i=0;i<slots.Length;i++) {
                string key=d.finishes[i]; if(string.IsNullOrEmpty(key)) continue;
                int slot=i;
                browsing.MaterialAsset(key,delegate(Material mat){
                    if(!this || token!=epoch || !renderer || !mat) return;
                    slots[slot]=mat; renderer.sharedMaterials=slots;
                });
            }
            message="Geometry preview. Unresolved finishes use temporary grey.";
        }
        void PreviewModel() {
            epoch++; if(preview) Destroy(preview);
            var camera=LodgePicking.CameraForView(); if(!camera || !model) return;
            var ghost=new GameObject("Native prefab preview");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(ghost,shown.Scene); preview=ghost;
            var parents=new Dictionary<Transform,Transform>(); parents[model.transform]=ghost.transform;
            foreach(var source in model.GetComponentsInChildren<Transform>(true)) {
                if(source!=model.transform) {
                    var t=new GameObject(source.name).transform; t.SetParent(parents[source.parent],false);
                    t.localPosition=source.localPosition; t.localRotation=source.localRotation; t.localScale=source.localScale;
                    t.gameObject.SetActive(source.gameObject.activeSelf); parents[source]=t;
                }
                var filter=source.GetComponent<MeshFilter>(); var renderer=source.GetComponent<MeshRenderer>();
                var dst=parents[source].gameObject;
                if(filter && filter.sharedMesh && renderer && renderer.enabled) {
                    dst.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
                    dst.AddComponent<MeshRenderer>().sharedMaterials=renderer.sharedMaterials; continue;
                }
                var d=source.GetComponent<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>();
                if(!d || d.MeshReference==null) continue;
                // Only the highest detail level is useful in an unanimated preview.
                if(d.LodMask>0 && (d.LodMask&1)==0) continue;
                var slots=d.MaterialReferences; if(slots==null) continue;
                browsing.Try<Mesh>(Convert.ToString(d.MeshReference.RuntimeKey),delegate(Mesh mesh) {
                    if(!mesh || !dst || preview!=ghost) return;
                    dst.AddComponent<MeshFilter>().sharedMesh=mesh; var r=dst.AddComponent<MeshRenderer>();
                    var mats=new Material[mesh.subMeshCount]; r.sharedMaterials=mats;
                    for(int i=0;i<Math.Min(mats.Length,slots.Length);i++) {
                        int index=i; if(slots[i]==null) continue;
                        browsing.Try<Material>(Convert.ToString(slots[i].RuntimeKey),delegate(Material m){
                            if(r && preview==ghost && m) { mats[index]=m; r.sharedMaterials=mats; }
                        });
                    }
                    FitPreview(ghost);
                });
            }
            FitPreview(ghost); message="Visual preview only. Gameplay scripts and physics are excluded.";
        }
        static void FitPreview(GameObject ghost) {
            var camera=LodgePicking.CameraForView(); if(!camera || !ghost) return;
            ghost.transform.position=Vector3.zero; ghost.transform.localScale=Vector3.one;
            Bounds b=new Bounds(); bool any=false;
            foreach(var r in ghost.GetComponentsInChildren<MeshRenderer>()) {
                if(!any) b=r.bounds; else b.Encapsulate(r.bounds); any=true;
            }
            float s=1f/Mathf.Max(.05f,b.size.magnitude);
            ghost.transform.localScale=Vector3.one*s;
            ghost.transform.position=camera.transform.position+camera.transform.forward*2.5f-b.center*s;
        }
        void DrawBrowser(LodgeEditor ed) {
            GUILayout.Label("Native asset catalogue");
            assetSearch=GUILayout.TextField(assetSearch);
            var kinds=new[]{"All","Prefab","Model","Material"};
            assetKind=kinds[GUILayout.Toolbar(Array.IndexOf(kinds,assetKind),kinds)];
            if(!discovering && ActionButton("Discover named retail catalogue entries")) {
                discovering=true; StartCoroutine(NativeLibrary.Discover(delegate(int added){
                    discovering=false;lastFilter=null;
                    SetMessage("Added "+added+" named native GUID entries from loaded catalogues.",Outcome.Success);
                }));
            }
            DrawCoverage();
            string filter=assetKind+"|"+assetSearch;
            if(filter!=lastFilter) {
                matches.Clear(); page=0; lastFilter=filter;
                string[] words=assetSearch.Replace("bookshelf","shelf").Replace("Bookshelf","shelf").Split(new[]{' ','_'},StringSplitOptions.RemoveEmptyEntries);
                foreach(var row in NativeLibrary.Rows) {
                    if(assetKind!="All" && row.kind!=assetKind) continue;
                    bool ok=true; foreach(string w in words) if(row.path.IndexOf(w,StringComparison.OrdinalIgnoreCase)<0 && row.guid.IndexOf(w,StringComparison.OrdinalIgnoreCase)<0) {ok=false;break;}
                    if(ok) matches.Add(row);
                }
            }
            Page(ref page,matches.Count,8);
            for(int i=page*8;i<Math.Min(matches.Count,(page+1)*8);i++) if(ActionButton(matches[i].Label)) {Choose(matches[i]);throw new RefreshWindow();}
            if(record!=null) {
                GUILayout.Label(record.name+" · "+record.kind); Feedback(availability,assetOutcome);
                assetDetails=GUILayout.Toggle(assetDetails,"Source details");
                if(assetDetails) {
                    GUILayout.Label(record.path+"\n"+record.guid);
                    if(browsing!=null && browsing.Trace.Length>0) GUILayout.Label(browsing.Trace);
                    if(sourceMaterials.Length>0) GUILayout.Label("Referenced finishes · "+sourceMaterials);
                    if(chosenMesh) GUILayout.Label(chosenMesh.vertexCount+" vertices · "+chosenMesh.subMeshCount+" submeshes · bounds "+chosenMesh.bounds.size.ToString("F3"));
                    if(record.kind!="Material") {
                        subName=GUILayout.TextField(subName);
                        if(subName.Length>0 && ActionButton("Resolve named mesh")) LoadSubmesh(record,subName,++epoch);
                    }
                    if(ActionButton("Export catalogue TSV")) { NativeLibrary.Export();SetMessage("Wrote native-catalogue.tsv.",Outcome.Success); }
                    if(assetSearch.Trim().Length>=2 && ActionButton("Check matching resident mesh names")) {
                        var names=new List<string>(); foreach(var m in Resources.FindObjectsOfTypeAll<Mesh>())
                            if(m.name.IndexOf(assetSearch,StringComparison.OrdinalIgnoreCase)>=0) names.Add(m.name+" · "+m.vertexCount+" vertices");
                        residentMatches=names.ToArray();
                    }
                    if(residentMatches.Length>0) Pick("Resident meshes","Inspect list",residentMatches);
                }
                if(ActionButton("Retry selected native reference")) {Choose(record);throw new RefreshWindow();}
                if(!chosenMesh && !model && record.kind!="Material") Feedback(assetOutcome==Outcome.Unavailable ? "Geometry unavailable for preview or placement." : "Checking geometry for preview and placement.",assetOutcome);
                if(record.kind=="Material") GUILayout.Label("Choose this finish in a placed surface or mesh inspector to apply it.");
                if(model && record.kind=="Prefab") {
                    if(ActionButton("Preview prefab geometry")) PreviewModel();
                    if(ed && prefabAllowed) {
                        if(ActionButton("Place decorative prefab")) ed.AddDecoration(record.guid);
                    } else if(ed) GUILayout.Label("Full prefab unavailable · "+prefabReason);
                }
                if(candidates.Count>1 || (!chosenMesh && candidates.Count==1)) {
                    var names=new List<string>(); for(int i=0;i<candidates.Count;i++) names.Add(i+" · "+candidates[i].name);
                    var choice=Pick("Source mesh",chosenMesh ? chosenMesh.name : "Select",names); if(choice!=null) SelectMesh(names.IndexOf(choice));
                }
                if(chosenMesh) {
                    GUILayout.Label("Static geometry · "+chosenMesh.name);
                    AssetSlots();
                    if(ActionButton("Preview complete mesh")) {geometry=null;components=null;PreviewMesh(CurrentDesign(true));}
                    if(ed && ActionButton("Place static mesh")) {geometry=null;components=null;ed.PlaceNew(CurrentDesign().Key());}
                    if(ed && ActionButton("Open mesh extraction")) {tab=3;windowScroll=Vector2.zero;throw new RefreshWindow();}
                    if(preview && ActionButton("Clear preview")) {epoch++;Destroy(preview);}
                }
            }
            if(ed && ActionButton("Refresh saved recipes")) savedNames=Directory.Exists(MeshDesign.Folder) ?
                Array.ConvertAll<string,string>(Directory.GetFiles(MeshDesign.Folder,"*.json"),Path.GetFileNameWithoutExtension) : new string[0];
            if(ed && savedNames.Length>0) {
                var choice=Pick("Place saved recipe","Select",savedNames);
                if(choice!=null) {
                    var d=JsonConvert.DeserializeObject<MeshDesign>(File.ReadAllText(Path.Combine(MeshDesign.Folder,choice+".json")));
                    var key=d.Key(); MeshDesign.Decode(key); ed.PlaceNew(key);
                }
            }
        }
        void AssetSlots() {
            for(int i=0;i<chosenMesh.subMeshCount;i++) {
                string k; bool overridden=meshOverrides.TryGetValue(i,out k);
                var rec=NativeLibrary.Record((overridden ? k : NativeFinish(i))??"");
                if(ActionButton((editSlot==i ? "▶ " : "")+"Slot "+i+" · "+(rec==null ? "Native finish unknown" : rec.name)+(overridden ? " (override)" : ""))) editSlot=i;
            }
            meshOverrides.TryGetValue(editSlot,out meshOverride); string old=meshOverride??"";
            meshOverride=old; MaterialChoice(ref meshOverride,"Choose slot finish","Native finish");
            if(meshOverride!=old) { if(meshOverride.Length==0) meshOverrides.Remove(editSlot); else meshOverrides[editSlot]=meshOverride; }
            if(meshOverrides.Count>0 && ActionButton("Restore all source finishes")) meshOverrides.Clear();
        }
        void ExtractionTab(LodgeEditor ed) {
            if(!chosenMesh) {GUILayout.Label("Select a model or prefab mesh in Add assets first.");return;}
            GUILayout.Label("Extract from "+chosenMesh.name);
            AssetSlots();
            if(chosenMesh.subMeshCount>1) {
                var names=new List<string>(); for(int i=0;i<chosenMesh.subMeshCount;i++) names.Add("Slot "+i+" · "+(chosenMesh.GetIndexCount(i)/3)+" triangles");
                var choice=Pick("Extract submesh",names[extractSub],names);
                if(choice!=null) {extractSub=names.IndexOf(choice);epoch++;geometry=null;components=null;if(preview) Destroy(preview); throw new RefreshWindow();}
            }
            if(geometry==null) {if(ActionButton("Analyze components")) StartRead();return;}
            DrawExtraction();
            if(geometry==null) return;
            if(ActionButton("Compare included / excluded geometry")) ComponentPreview();
            if(ActionButton("Preview selected geometry")) PreviewMesh(CurrentDesign(true));
            if(ActionButton("Place selected geometry")) ed.PlaceNew(CurrentDesign().Key());
            recipeLabel=GUILayout.TextField(recipeLabel);
            if(ActionButton("Save reusable extraction")) {CurrentDesign().Save(recipeLabel); message="Saved "+recipeLabel;}
        }
        void ComponentPreview() {
            if(preview) Destroy(preview);
            var ghost=new GameObject("Component comparison"); preview=ghost; epoch++;
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(ghost,shown.Scene);
            // Separate preview meshes share the same original pivot and scale. Their
            // private property blocks tint only the preview, even for shared HDRP assets.
            var m=Diagnostic();
            var keep=components.Ranges(included); var rest=new HashSet<int>();
            for(int i=0;i<components.parts.Count;i++) if(!included.Contains(i)) rest.Add(i);
            var omitted=components.Ranges(rest);
                foreach(bool kept in new[]{true,false}) {
                    var ranges=kept ? keep : omitted; if(ranges.Length==0) continue;
                    var mesh=geometry.Extract(kept ? "Included" : "Excluded",ranges,0,false,0,0);
                    var obj=new GameObject(mesh.name); obj.transform.SetParent(ghost.transform,false);
                    obj.AddComponent<LodgeMeshOwner>().owned=mesh;obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var render=obj.AddComponent<MeshRenderer>();render.sharedMaterial=m;
                    var props=new MaterialPropertyBlock();var tint=kept ? new Color(.2f,1,.7f) : new Color(.18f,.18f,.18f);
                    props.SetColor("_UnlitColor",tint);props.SetColor("_BaseColor",tint);props.SetColor("_Color",tint);render.SetPropertyBlock(props);
                }
                FitPreview(ghost); message="Component comparison · green included, dark excluded. Advanced filters apply to the result preview.";
        }
        void Page(ref int p,int total,int size) {
            int last=Math.Max(0,(total-1)/size); p=Mathf.Clamp(p,0,last);
            using(new GUILayout.HorizontalScope()) {
                if(ActionButton("Previous")) p=Math.Max(0,p-1);
                GUILayout.Label((p+1)+" / "+(last+1)+" · "+total);
                if(ActionButton("Next")) p=Math.Min(last,p+1);
            }
        }
        void DrawExtraction() {
            if(ActionButton("Select all components")) for(int i=0;i<components.parts.Count;i++) included.Add(i);
            if(ActionButton("Clear component selection")) included.Clear();
            int triangles=0; foreach(int i in included) triangles+=components.parts[i].Count;
            GUILayout.Label(included.Count+" selected · "+triangles+" triangles before advanced filters");
            Page(ref componentPage,components.parts.Count,6);
            for(int i=componentPage*6;i<Math.Min(components.parts.Count,(componentPage+1)*6);i++) {
                bool selected=GUILayout.Toggle(included.Contains(i),"Part "+i+" · "+components.parts[i].Count+" triangles");
                if(selected) included.Add(i); else included.Remove(i);
            }
            advancedExtraction=GUILayout.Toggle(advancedExtraction,"Advanced ranges and spatial filter");
            if(!advancedExtraction) return;
            GUILayout.Label("Optional index ranges (start,count pairs override component selection)");
            rangeText=GUILayout.TextField(rangeText);
            GUILayout.Label("Keep triangles inside ±X (metres, 0 disables)");
            limitX=GUILayout.TextField(limitX); centerPivot=GUILayout.Toggle(centerPivot,"Center extracted pivot");
            if(ActionButton("Return to complete mesh")) { geometry=null; components=null; throw new RefreshWindow(); }
        }
    }
}
