using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Awaken.TG.Assets;
using Awaken.TG.Main.Heroes.Items;
using Awaken.TG.Main.Templates;
using Awaken.TG.MVC;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace GiantNestLodge {
    internal sealed class NativeRecord {
        internal string guid,path,name,kind;
        internal string Label { get { return name+" · "+kind+" · "+guid.Substring(0,8); } }
    }
    // Source paths are build-time metadata. Resource locators determine availability on this installation.
    internal static partial class NativeLibrary {
        internal static readonly List<NativeRecord> Rows=new List<NativeRecord>();
        static readonly Dictionary<string,NativeRecord> byGuid=new Dictionary<string,NativeRecord>();
        static NativeLibrary() {
            using(var stream=typeof(NativeLibrary).Assembly.GetManifestResourceStream("GiantNest.NativeIndex"))
            using(var reader=new StreamReader(stream)) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    int tab=line.IndexOf('\t'); if(tab!=32) continue;
                    string path=line.Substring(tab+1), guid=line.Substring(0,tab);
                    var row=new NativeRecord{guid=guid,path=path,name=Path.GetFileNameWithoutExtension(path),
                        kind=path.EndsWith(".mat",StringComparison.OrdinalIgnoreCase) ? "Material" :
                            path.EndsWith(".fbx",StringComparison.OrdinalIgnoreCase) ? "Model" : "Prefab"};
                    Rows.Add(row); byGuid[guid]=row;IndexFamily(row);
                }
            }
        }
        internal static NativeRecord Record(string guid) {
            if(string.IsNullOrEmpty(guid)) return null;
            NativeRecord row; if(byGuid.TryGetValue(guid,out row)) return row;
            if(LodgeEditor.IsGuid(guid)) foreach(var locator in Addressables.ResourceLocators) {
                row=DiscoverOne(locator,guid); if(row!=null) return row;
            }
            return null;
        }
        internal static IResourceLocation Location(string key,Type type) {
            foreach(var locator in Addressables.ResourceLocators) {
                IList<IResourceLocation> results;
                if(locator.Locate(key,type,out results) && results!=null && results.Count>0) return results[0];
            }
            return null;
        }
        internal static NativeRecord CompanionMesh(NativeRecord prefab) {
            if(prefab.kind!="Prefab" || prefab.path.IndexOf("/Items/Prefabs/",StringComparison.OrdinalIgnoreCase)<0) return null;
            string path=prefab.path.Substring(0,prefab.path.LastIndexOf("/Prefabs/",StringComparison.OrdinalIgnoreCase))+"/Meshes/Mesh_"+prefab.name+".fbx";
            return Rows.Find(r=>string.Equals(r.path,path,StringComparison.OrdinalIgnoreCase));
        }
        internal static bool UniqueMaterialName(NativeRecord wanted) {
            return !Rows.Exists(r=>r!=wanted && r.kind=="Material" && string.Equals(r.name,wanted.name,StringComparison.OrdinalIgnoreCase));
        }
        internal static void Export() {
            Directory.CreateDirectory(LayoutStore.DirectoryPath);
            using(var file=new StreamWriter(Path.Combine(LayoutStore.DirectoryPath,"native-catalogue.tsv"))) {
                file.WriteLine("Source GUID\tKind\tName\tProject path");
                foreach(var r in Rows) file.WriteLine(r.guid+"\t"+r.kind+"\t"+r.name+"\t"+r.path);
            }
        }
    }
    // Reuse typed operations per lodge lifetime. In particular a model and its embedded mesh
    // may have the same source GUID but are different typed operations.
    internal sealed partial class NativeModels : IDisposable {
        readonly Dictionary<string,AsyncOperationHandle> operations=new Dictionary<string,AsyncOperationHandle>();
        readonly Dictionary<string,string> outcomes=new Dictionary<string,string>();
        readonly List<ARAssetReference> gameReferences=new List<ARAssetReference>();
        internal string Details(string key,Type type) {
            string result; return outcomes.TryGetValue(type.Name+"|"+key,out result) ? result : "Indexed; this reference has not been tested.";
        }
        internal Action<GameObject> InspectSource;
        readonly List<string> trace=new List<string>();
        internal string Trace {get {return string.Join("\n",trace.ToArray());}}
        void Note(string route) {
            if(trace.Count==24) trace.RemoveAt(0);
            trace.Add(route);
        }
        bool disposed;
        internal void Try<T>(string key,Action<T> next) where T:UnityEngine.Object {
            var loc=NativeLibrary.Location(key,typeof(T));
            string probe=typeof(T).Name+"|"+key;
            if(loc==null) { outcomes[probe]="No "+typeof(T).Name+" location for "+key+" in the active retail locators."; Note(outcomes[probe]); next(null);return; }
            TryAt<T>(key,loc,0,next);
        }
        void TryAt<T>(string key,IResourceLocation loc,int ordinal,Action<T> next) where T:UnityEngine.Object {
            string probe=typeof(T).Name+"|"+key;
            string id=typeof(T).Name+"|"+loc.ProviderId+"|"+loc.InternalId+"|"+key+"|"+ordinal;
            AsyncOperationHandle raw;
            AsyncOperationHandle<T> h;
            if(operations.TryGetValue(id,out raw) && raw.IsDone && raw.Status==AsyncOperationStatus.Failed) {
                operations.Remove(id); Addressables.Release(raw);
            }
            if(operations.TryGetValue(id,out raw)) h=raw.Convert<T>();
            else {
                h=Addressables.LoadAssetAsync<T>(loc); operations.Add(id,h);
                if(key.Contains(NativeGeometry.DoorGuid) || key.Contains(NativeGeometry.WindowGuid) || key.Contains("Cuanacht_Window_01") || key.Contains("Forlorn_Door_01"))
                    LodgePlugin.Log.LogInfo("Lodge native request "+typeof(T).Name+" · "+key+" · "+loc.ProviderId);
            }
            Action<AsyncOperationHandle<T>> done=delegate(AsyncOperationHandle<T> op) {
                if(disposed) return;
                bool ok=op.Status==AsyncOperationStatus.Succeeded && op.Result;
                outcomes[probe]=ok ? "Provider returned "+typeof(T).Name+" via "+loc.ProviderId : "Provider "+loc.ProviderId+" failed: "+op.OperationException;
                if(ok) outcomes[probe]+=" · "+op.Result.name;
                Note(probe+" · "+outcomes[probe]); next(ok ? op.Result : null);
            };
            if(h.IsDone) done(h); else h.Completed+=done;
        }
        internal void Mesh(string guid,string name,int vertices,int submeshes,Action<Mesh> use,Action<string> fail,bool allowResident=false) {
            name=VisualName(guid,name);
            if(IsCollisionMesh(name)) {fail("Collision mesh excluded: "+name);return;}
            var accept=use;
            use=delegate(Mesh mesh) {
                if(!Matches(mesh,name,vertices,submeshes)) {fail("Mesh identity differs from "+name);return;}
                outcomes["Mesh|"+guid]=mesh.name+" · "+(trace.Count>0 ? trace[trace.Count-1] : "matched mesh signature");
                accept(mesh);
            };
            var record=NativeLibrary.Record(guid);
            string path=record==null ? guid : record.path;
            var keys=new List<string>();
            if(vertices<0 && submeshes<0 && !name.EndsWith("_LOD0",StringComparison.Ordinal)) {
                keys.Add(guid+"["+name+"_LOD0]");keys.Add(path+"["+name+"_LOD0]");
            }
            keys.Add(guid+"["+name+"]");keys.Add(path+"["+name+"]");keys.Add(guid);keys.Add(path);
            ResolveMesh(keys.ToArray(),0,name,vertices,submeshes,use,delegate {
                Model(guid,delegate(GameObject model) {
                    Mesh candidate=null;
                    if(model) foreach(var f in model.GetComponentsInChildren<MeshFilter>(true))
                        if(Matches(f.sharedMesh,name,vertices,submeshes)) {
                            if(candidate && candidate!=f.sharedMesh) { fail("Ambiguous mesh signature in "+path); return; }
                            candidate=f.sharedMesh;
                        }
                    if(model) foreach(var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if(Matches(r.sharedMesh,name,vertices,submeshes)) {
                            if(candidate && candidate!=r.sharedMesh) {fail("Ambiguous skinned mesh signature in "+path);return;}
                            candidate=r.sharedMesh;
                        }
                    if(candidate) { if(InspectSource!=null) InspectSource(model); Note("Matched model child "+model.name+" / "+candidate.name); use(candidate); return; }
                    Associated(guid,delegate(GameObject prefab) {
                        Action absent=delegate {
                            if(allowResident || (record!=null && VisualName(guid,record.name)!=record.name && name==VisualName(guid,record.name))) {
                                Mesh resident=null;bool ambiguous=false;
                                foreach(var m in Resources.FindObjectsOfTypeAll<Mesh>())
                                if(Matches(m,name,vertices,submeshes)) {
                                        if(resident && resident!=m) {ambiguous=true;break;}
                                        resident=m;
                                    }
                                if(resident && !ambiguous) {Note("Unique resident visual "+name+" ("+guid+")");use(resident);return;}
                            }
                            Dependency<Mesh>(record,name,delegate(Mesh dependency) {
                                if(dependency && (vertices<0 || dependency.vertexCount==vertices) && (submeshes<0 || dependency.subMeshCount==submeshes)) {use(dependency);return;}
                                ItemMesh(guid,name,vertices,submeshes,use,delegate(string detail){
                                string reason="Could not resolve "+name+" ["+guid+"]. "+Details(guid,typeof(Mesh))+" "+detail;
                                Note(reason);LodgePlugin.Log.LogWarning(reason);fail(reason);
                                });
                            });
                        };
                        if(!prefab) {absent();return;}
                        Mesh match=null;
                        foreach(var f in prefab.GetComponentsInChildren<MeshFilter>(true)) if(Matches(f.sharedMesh,name,vertices,submeshes)) {
                            if(match && match!=f.sharedMesh) {fail("Ambiguous mesh in "+prefab.name);return;}
                            match=f.sharedMesh;
                        }
                        if(match) {if(InspectSource!=null) InspectSource(prefab);Note("Matched associated prefab "+prefab.name+" / "+match.name);use(match);return;}
                        var refs=new List<string>();
                        foreach(var d in prefab.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true))
                            if(d.MeshReference!=null && d.MeshReference.AssetGUID==guid) refs.Add(Convert.ToString(d.MeshReference.RuntimeKey));
                        ResolveMesh(refs.ToArray(),0,name,vertices,submeshes,use,absent);
                    });
                });
            });
        }
        // Only geometry is extracted from native item definitions. A weapon, pickable
        // or other gameplay prefab must never be instantiated via this fallback.
        void ItemMesh(string guid,string name,int vertices,int slots,Action<Mesh> use,Action<string> fail) {
            var row=NativeLibrary.Record(guid);
            if(row==null || row.path.IndexOf("/Items/Meshes/",StringComparison.OrdinalIgnoreCase)<0) {fail("No indexed item-model association.");return;}
            var provider=World.Services==null ? null : World.Services.TryGet<TemplatesProvider>(false);
            if(provider==null || !provider.AllLoaded) {fail("Item templates are not ready; retry in the lodge.");return;}
            string stem=row.name.StartsWith("Mesh_",StringComparison.Ordinal) ? row.name.Substring(5) : row.name;
            var sibling=NativeLibrary.Rows.Find(r=>r.kind=="Prefab" && r.name==stem && r.path.Contains("/Items/Prefabs/"));
            bool bookstoreBook=guid=="a725e3e05a8cf4844a76908ecd48fd0c";
            const string bookOwner="Item_Read_Book_04_Old";
            var references=new List<ARAssetReference>();
            var keys=new HashSet<string>();
            if(bookstoreBook) {
                foreach(var template in provider.GetAllOfType<Awaken.TG.Main.Locations.Setup.LocationTemplate>(TemplateTypeFlag.Regular)) {
                    if(!template || template.name!=bookOwner) continue;
                    var spec=template.GetComponent<Awaken.TG.Main.Locations.Setup.LocationSpec>();
                    var visual=spec ? spec.PrefabReference : null;
                    if(visual!=null && visual.IsSet && keys.Add(visual.RuntimeKey)) references.Add(visual.DeepCopy());
                }
            }
            // Props such as BookOld are shared across readable-item definitions.
            // Use token matches to order native pick/drop references, never as proof
            // of mesh identity. Bound the number of additional prefab loads.
            var words=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(stem,@"[A-Z]?[a-z]+|[A-Z]+(?![a-z])"))
                if(word.Length>=3 && word.Value!="Prop" && word.Value!="Item") words.Add(word.Value);
            var alternatives=new Dictionary<string,ARAssetReference>(StringComparer.Ordinal);
            var frequency=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach(var item in provider.GetAllOfType<ItemTemplate>(TemplateTypeFlag.Regular)) {
                if(bookstoreBook && item.name!=bookOwner) continue;
                var drop=item.DropPrefab; var pick=item.PickablePrefab;
                bool linked=sibling!=null && ((drop!=null && drop.AssetGUID==sibling.guid) || (pick!=null && pick.AssetGUID==sibling.guid));
                // This specific definition is indexed separately from the art model.
                // The template name suggests candidates only. Accept only the requested
                // model identity from the referenced visual. The retail drop can be shared.
                string itemName=stem.StartsWith("Item_",StringComparison.Ordinal) ? stem.Substring(5) : stem;
                string family=itemName;
                int suffix=family.LastIndexOf('_'); int number;
                if(suffix>0 && int.TryParse(family.Substring(suffix+1),out number)) family=family.Substring(0,suffix);
                if(!bookstoreBook && !linked && !(family.Length>=4 && item.name.EndsWith("_"+family,StringComparison.OrdinalIgnoreCase))) {
                    if(stem.StartsWith("Prop_",StringComparison.Ordinal) && Array.Exists(item.name.Split('_'),words.Contains)) {
                        foreach(var source in new[]{drop,pick}) if(source!=null && source.IsSet) {
                            string key=source.RuntimeKey;
                            int count;frequency.TryGetValue(key,out count);frequency[key]=count+1;
                            if(!alternatives.ContainsKey(key)) alternatives[key]=source.Get();
                        }
                    }
                    continue;
                }
                var equip=item.GetAttachment<Awaken.TG.Main.Heroes.Items.Attachments.ItemEquipSpec>();
                if(equip!=null) {
                    var variants=equip.RetrieveMobItemsInstance();
                    if(variants!=null) foreach(var variant in variants) {
                        var visual=variant.ItemPrefabDeepCopy;
                        if(visual!=null && visual.IsSet && keys.Add(visual.RuntimeKey)) references.Add(visual);
                    }
                }
                foreach(var source in new[]{drop,pick}) if(source!=null && source.IsSet && keys.Add(source.RuntimeKey)) references.Add(source.Get());
            }
            var ranked=new List<string>(alternatives.Keys);
            ranked.Sort(delegate(string a,string b){int order=frequency[b].CompareTo(frequency[a]);return order!=0 ? order : string.CompareOrdinal(a,b);});
            int remaining=8;
            foreach(string key in ranked) if(keys.Add(key)) {
                references.Add(alternatives[key]);
                if(--remaining==0) break;
            }
            var attempts=new List<string>(); int i=0;
            Action next=null;
            next=delegate {
                if(disposed) return;
                if(i>=references.Count) {fail(references.Count==0 ? (bookstoreBook ? "No recoverable visual reference on "+bookOwner : "No matching item-template visual reference.") : string.Join("; ",attempts.ToArray()));return;}
                var reference=references[i++];
                Action releaseAndContinue=delegate {
                    if(!disposed && gameReferences.Remove(reference)) {reference.ReleaseAsset();next();}
                };
                try {
                    gameReferences.Add(reference);
                    var loading=reference.LoadAsset<GameObject>();
                    loading.OnComplete(delegate(ARAsyncOperationHandle<GameObject> loaded){
                        if(disposed) return;
                        var go=loaded.Status==AsyncOperationStatus.Succeeded ? loaded.Result : null;
                        if(!go) {attempts.Add("Item visual unavailable: "+reference.RuntimeKey);releaseAndContinue();return;}
                        var unique=new HashSet<Mesh>();
                        foreach(var filter in go.GetComponentsInChildren<MeshFilter>(true)) if(filter.sharedMesh) unique.Add(filter.sharedMesh);
                        foreach(var skinned in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if(skinned.sharedMesh) unique.Add(skinned.sharedMesh);
                        Mesh matched=null; bool ambiguous=false;
                        foreach(var mesh in unique) if(Matches(mesh,name,vertices,slots)) {
                            if(matched && matched!=mesh) ambiguous=true;
                            matched=mesh;
                        }
                        if(matched && !ambiguous) {if(InspectSource!=null) InspectSource(go);Note("Validated item visual "+go.name+" / "+matched.name);use(matched);return;}
                        
                        var drakes=new List<string>();
                        foreach(var renderer in go.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true))
                            if(renderer.MeshReference!=null && renderer.MeshReference.AssetGUID==guid && (renderer.LodMask==0 || (renderer.LodMask&1)!=0))
                                drakes.Add(Convert.ToString(renderer.MeshReference.RuntimeKey));
                        int kandra=0;
                        foreach(var component in go.GetComponentsInChildren<Component>(true))
                            if(component && component.GetType().FullName=="Awaken.Kandra.KandraRenderer") kandra++;
                        attempts.Add("Loaded "+go.name+" via "+reference.RuntimeKey+"; no matching geometry among "+unique.Count+" meshes and "+drakes.Count+" Drake refs, "+kandra+" Kandra renderers");
                        ResolveMesh(drakes.ToArray(),0,name,vertices,slots,delegate(Mesh verified) {
                            if(InspectSource!=null) InspectSource(go);use(verified);
                        },releaseAndContinue);
                    },delegate { if(!disposed) {attempts.Add("Cancelled: "+reference.RuntimeKey);releaseAndContinue();} });
                } catch(Exception ex) {attempts.Add(reference.RuntimeKey+": "+ex.Message);releaseAndContinue();}
            };
            if(bookstoreBook) {
                Try<GameObject>(bookOwner,delegate(GameObject prefab) {
                    if(!prefab || prefab.name!=bookOwner) {Note("No direct prefab for bookstore owner "+bookOwner);next();return;}
                    var keysFromOwner=new SortedSet<string>(StringComparer.Ordinal);
                    var meshes=new HashSet<Mesh>();
                    foreach(var node in prefab.GetComponentsInChildren<Transform>(true)) {
                        if(node.name!=row.name) continue;
                        foreach(var f in node.GetComponentsInChildren<MeshFilter>(true))
                            if(Matches(f.sharedMesh,name,vertices,slots)) meshes.Add(f.sharedMesh);
                        foreach(var d in node.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true))
                            if(d.MeshReference!=null && d.MeshReference.AssetGUID==guid)
                                keysFromOwner.Add(Convert.ToString(d.MeshReference.RuntimeKey));
                    }
                    if(meshes.Count==1) foreach(var mesh in meshes) {
                        if(InspectSource!=null) InspectSource(prefab);
                        Note("Validated "+bookOwner+" / "+row.name+" / "+mesh.name);use(mesh);return;
                    }
                    ResolveMesh(new List<string>(keysFromOwner).ToArray(),0,name,vertices,slots,use,next);
                });
                return;
            }
            next();
        }
        // A sibling prefab's filename is only a lookup hint. The caller must match
        // the actual mesh or its native reference before accepting geometry or finishes.
        internal void Associated(string guid,Action<GameObject> next) {
            var r=NativeLibrary.Record(guid);
            if(r==null || r.kind!="Model") {next(null);return;}
            string dir=Path.GetDirectoryName(r.path).Replace('\\','/');
            string parent=Path.GetDirectoryName(dir).Replace('\\','/');
            string stem=r.name.StartsWith("Mesh_",StringComparison.OrdinalIgnoreCase) ? r.name.Substring(5) : r.name;
            string path=parent+"/Prefabs/"+stem+".prefab";
            var prefab=NativeLibrary.Rows.Find(x=>x.kind=="Prefab" && string.Equals(x.path,path,StringComparison.OrdinalIgnoreCase));
            if(prefab==null) next(null); else Model(prefab.guid,next);
        }
        internal static string VisualName(string guid,string name) {
            if(guid=="da6df68b2be849b44bee2819d59d88a5" && name=="Mesh_Cupboard_01") return "SM_Cupboard_01_LOD0";
            if(guid=="ab67e80480a22b5438f7d954f9960218" && name=="Mesh_Cupboard_02") return "SM_Cupboard_02_LOD0";
            return name;
        }
        internal static bool IsCollisionMesh(string name) {
            if(string.IsNullOrEmpty(name)) return true;
            foreach(string prefix in new[]{"UCX_","UBX_","USP_","UCP_","COL_","Collider_"})
                if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        internal static bool Matches(Mesh m,string name,int vertices,int submeshes) {
            if(!m || IsCollisionMesh(m.name)) return false;
            if(name=="SM_Cupboard_01_LOD0" || name=="SM_Cupboard_02_LOD0") {
                bool first=name=="SM_Cupboard_01_LOD0";
                var size=first ? new Vector3(2.08f,2.16f,.56f) : new Vector3(2.03f,1.94f,.52f);
                if(m.name!=name || m.vertexCount!=(first ? 386 : 402) || m.subMeshCount!=1 ||
                    (m.bounds.size-size).sqrMagnitude>.0001f) return false;
            }
            return (m.name==name || (vertices<0 && submeshes<0 && m.name==name+"_LOD0")) && (vertices<0 || m.vertexCount==vertices) && (submeshes<0 || m.subMeshCount==submeshes);
        }
        void ResolveMesh(string[] keys,int i,string name,int vertices,int submeshes,Action<Mesh> use,Action end) {
            if(i==keys.Length) { end(); return; }
            string key=keys[i];
            var locations=new List<IResourceLocation>();
            foreach(var locator in Addressables.ResourceLocators) {
                IList<IResourceLocation> matches;
                if(!locator.Locate(key,typeof(Mesh),out matches) || matches==null) continue;
                foreach(var loc in matches) if(!locations.Contains(loc)) locations.Add(loc);
            }
            if(locations.Count>16) {Note("Ambiguous mesh key "+key+" has "+locations.Count+" locations");ResolveMesh(keys,i+1,name,vertices,submeshes,use,end);return;}
            int next=0; Mesh found=null;bool ambiguous=false;
            Action visit=null;
            visit=delegate {
                if(disposed) return;
                if(next==locations.Count) {
                    if(found && !ambiguous) {Note("Validated "+found.name+" via "+key);use(found);return;}
                    if(ambiguous) Note("Multiple distinct visual meshes matched "+key);
                    ResolveMesh(keys,i+1,name,vertices,submeshes,use,end);return;
                }
                var loc=locations[next++];
                TryAt<Mesh>(key,loc,next-1,delegate(Mesh mesh) {
                    if(Matches(mesh,name,vertices,submeshes)) {
                        if(found && found!=mesh) ambiguous=true;
                        found=mesh;
                    } else if(mesh) Note("Rejected "+mesh.name+" for requested "+name+" via "+loc.InternalId);
                    visit();
                });
            };
            visit();
        }
        static bool Named(UnityEngine.Object obj,NativeRecord row) {
            if(!obj) return false;
            if(row==null || string.Equals(obj.name,row.name,StringComparison.OrdinalIgnoreCase)) return true;
            var model=obj as GameObject;
            if(!model || row.kind!="Model") return false;
            foreach(var mesh in model.GetComponentsInChildren<MeshFilter>(true))
                if(Matches(mesh.sharedMesh,VisualName(row.guid,row.name),-1,-1)) return true;
            foreach(var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(Matches(skin.sharedMesh,VisualName(row.guid,row.name),-1,-1)) return true;
            return false;
        }
        void TemplatePrefab(NativeRecord row,Action<GameObject> done) {
            var provider=World.Services==null ? null : World.Services.TryGet<TemplatesProvider>(false);
            if(row.kind!="Prefab" || provider==null || !provider.AllLoaded) {done(null);return;}
            ARAssetReference source=null;
            string owner=null,ambiguousOwner=null; bool exactHousing=false;
            if(row.path.IndexOf("/Housing_Visuals/",StringComparison.OrdinalIgnoreCase)>=0) {
                string expected=row.name.Replace("Housing_Visual_","Housing_Furniture_");
                foreach(var template in provider.GetAllOfType<Awaken.TG.Main.Locations.Setup.LocationTemplate>(TemplateTypeFlag.Regular)) {
                    // Evaluating conditional location specs is only appropriate on candidate housing templates.
                    if(!template || !template.name.StartsWith("Housing_",StringComparison.OrdinalIgnoreCase)) continue;
                    var spec=template.GetComponent<Awaken.TG.Main.Locations.Setup.LocationSpec>();
                    if(!spec) continue;
                    try {
                        var reference=spec.PrefabReference;
                        if(reference!=null && reference.IsSet && (reference.RuntimeKey==row.guid || template.name==expected)) {
                            if(source!=null && reference.RuntimeKey!=row.guid && source.RuntimeKey!=reference.RuntimeKey) ambiguousOwner=template.name;
                            source=reference.DeepCopy();owner=template.name;
                            exactHousing=template.name==expected;
                            if(reference.RuntimeKey==row.guid) {ambiguousOwner=null;break;}
                        }
                    } catch(Exception ex) {Note("Housing template "+template.name+": "+ex.GetBaseException().Message);}
                }
            } else if(row.path.IndexOf("/Items/",StringComparison.OrdinalIgnoreCase)>=0) {
                foreach(var item in provider.GetAllOfType<ItemTemplate>(TemplateTypeFlag.Regular)) {
                    var pick=item.PickablePrefab;var drop=item.DropPrefab;
                    if(pick!=null && pick.AssetGUID==row.guid) source=pick.Get();
                    else if(drop!=null && drop.AssetGUID==row.guid) source=drop.Get();
                    if(source!=null) {owner=item.name;break;}
                }
            }
            if(ambiguousOwner!=null) {Note("Conflicting visual references on "+ambiguousOwner);done(null);return;}
            if(source==null) {done(null);return;}
            gameReferences.Add(source);
            Note("Probing template "+owner+" / "+source.RuntimeKey);
            bool completed=false;
            Action<GameObject> finish=delegate(GameObject result) {
                if(disposed || completed) return;
                completed=true;done(result);
            };
            try {
                source.LoadAsset<GameObject>().OnComplete(delegate(ARAsyncOperationHandle<GameObject> op) {
                    if(disposed) return;
                    var obj=op.Status==AsyncOperationStatus.Succeeded ? op.Result : null;
                    var linked=NativeLibrary.Record(source.RuntimeKey);
                    bool alternative=exactHousing && linked!=null && linked.kind=="Prefab" &&
                        (linked.path.StartsWith("Assets/3DAssets/Housing_Visuals/",StringComparison.OrdinalIgnoreCase) ||
                         linked.path.StartsWith("Assets/3DAssets/Props/Sets/",StringComparison.OrdinalIgnoreCase)) && Named(obj,linked);
                    if(Named(obj,row) || alternative) {
                        outcomes["GameObject|"+row.guid]=(Named(obj,row) ? "Validated requested prefab " : "Validated housing template visual ")+obj.name+" via "+owner+" / "+source.RuntimeKey;
                        Note(outcomes["GameObject|"+row.guid]);finish(obj);
                    } else {Note("Template visual identity unavailable or different: "+(obj ? obj.name : "(none)"));finish(null);}
                },delegate {finish(null);});
            } catch(Exception ex) {
                if(completed) throw;
                Note("Template "+owner+": "+ex.GetBaseException().Message);finish(null);
            }
        }
        internal void MaterialAsset(string guid,Action<Material> use) {
            var row=NativeLibrary.Record(guid);
            Try<Material>(guid,delegate(Material mat) {
                if(Named(mat,row) || row==null) use(mat);else Try<Material>(row.path,delegate(Material byPath){
                    if(Named(byPath,row)) {outcomes["Material|"+guid]=Details(row.path,typeof(Material));use(byPath);}else Dependency<Material>(row,null,use);
                });
            });
        }
        internal void Model(string guid,Action<GameObject> use) {
            Try<GameObject>(guid,delegate(GameObject model) {
                var rec=NativeLibrary.Record(guid);
                if(Named(model,rec) || rec==null) use(model); else Try<GameObject>(rec.path,delegate(GameObject exact){
                    if(Named(exact,rec)) {outcomes["GameObject|"+guid]=Details(rec.path,typeof(GameObject));Note("Matched exact model path "+rec.path);use(exact);}
                    else TemplatePrefab(rec,delegate(GameObject template) {
                        if(template) use(template);else Dependency<GameObject>(rec,null,use);
                    });
                });
            });
        }
        public void Dispose() {
            disposed=true; foreach(var op in operations.Values) if(op.IsValid()) Addressables.Release(op);
            operations.Clear();foreach(var lease in dependencyLeases) if(lease.IsValid()) Addressables.Release(lease);dependencyLeases.Clear();indirect.Clear();
            foreach(var reference in gameReferences) reference.ReleaseAsset(); gameReferences.Clear();
        }
    }
}
