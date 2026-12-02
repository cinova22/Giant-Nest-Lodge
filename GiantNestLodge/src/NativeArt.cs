using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using System.IO;

using Object=UnityEngine.Object;

namespace GiantNestLodge {
    // Keep addressable handles alive for as long as renderers use their assets.
    sealed class NativeArt : IDisposable {
        readonly Dictionary<string,AsyncOperationHandle> handles=new Dictionary<string,AsyncOperationHandle>();
        readonly Dictionary<string,Object> resident=new Dictionary<string,Object>();
        readonly Dictionary<string,List<Action<Object>>> waiting=new Dictionary<string,List<Action<Object>>>();
        readonly Dictionary<string,string> catalogNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<Material,string> materialKeys=new Dictionary<Material,string>();
        internal string MaterialKey(Material m) {
            if(!m) return "";
            string key;
            if(materialKeys.TryGetValue(m,out key)) return key;
            IndexNames();
            string path;
            if(catalogNames.TryGetValue(m.name,out path) && path!=null && path.EndsWith(".mat",StringComparison.OrdinalIgnoreCase) && Find(path,typeof(Material))!=null)
                return "asset:"+path;
            return m.name;
        }
        bool indexed,disposed;
        float nextRetry;
        void IndexNames() {
            if (indexed) return;
            indexed=true;
            foreach(var locator in Addressables.ResourceLocators) foreach(var key in locator.Keys) {
                string path=key as string;
                if(path==null || path.IndexOf('/')<0) continue;
                if(!path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".mat",StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".fbx",StringComparison.OrdinalIgnoreCase)) continue;
                string basename=Path.GetFileNameWithoutExtension(path);
                if(catalogNames.ContainsKey(basename) && catalogNames[basename]!=path) catalogNames[basename]=null;
                else catalogNames[basename]=path;
            }
        }
        internal SortedDictionary<string,string> ArchitecturalMaterials() {
            var result=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            result["Atlas_Wood_Construction_01"]="ffe2f15953d8cfe4b8022cf40bdc511d";
            result["Atlas_Wood_Construction_01_Burned_Snow"]="d12b27970c81c2946bf7555a46cd19f1";
            result["Atlas_Wood_Construction_01_Snow"]="ed47514be0d2362449e8ed9926b39ec6";
            result["Atlas_Wood_Construction_01_Snow_B"]="ea707e8f259cdfe45acee801a8a2ef52";
            result["Atlas_Wood_Construction_KF_02"]="64f74f336234abe458efc103053808cb";
            result["Atlas_Wood_Construction_KF_02_Purple"]="f0ef24389f8442f48a4af2d725d34186";
            result["Atlas_Wood_Construction_KF_03"]="6b71e6c331ac1cb4792bc37291faceb9";
            result["Atlas_Wood_Construction_KF_04"]="48510e263881b35459808a3c54dfeb3b";
            result["MI_Wood_01"]="f8101099e134359478950d771e2b0ff1";
            result["MI_Wood_01 [15c42ddc]"]="15c42ddcd3993e4409e59b6efb5213f0";
            result["MI_Wood_01_Snow"]="4f2f1f4b397e77b4692ba27064380126";
            result["Mat_Arch_ForlornPillar_Wooden_02"]="a7fd5ab91ed53954b8236ddd213eafd9";
            result["Mat_Arch_Forlorn_Deco_Wood_01"]="74c46a4c009a94c45afd13de782f8c66";
            result["Mat_Arch_Forlorn_Pillar_Wooden_01_A"]="5bebfe06640e4a64ea80edaf557816b2";
            result["Mat_Arch_Forlorn_Pillar_Wooden_01_B"]="24da755150f2ae44c98c9367a05c2607";
            result["Mat_Arch_Forlorn_Pillar_Wooden_01_C"]="6c385cccb49c1fa4ea07bd830b9e1d88";
            result["Mat_Arch_Forlorn_Wall_Stone_01_Snow"]="3fb3b0a69b609f8408be9da2fc69de78";
            result["Mat_Arch_Wooden_Beam_Massive"]="3ecc009d791aabb4b8ea74f2c53f3866";
            result["Mat_Deco_Door_Knocker_02"]="85e6832522bbaf74b861d6434375a47e";
            result["Mat_HoS_Wood"]="357f73d85313fb5489ea157be0026a9b";
            result["Mat_HoS_WoodenFloor"]="3e4d18e1b6ed2cc45b364850239d7eb3";
            result["Mat_HoS_WoodenWall"]="125fd06f1d1b9fb418941ff52c83583e";
            result["Mat_Resources_Iron_01"]="b0dc536f92addfd45a61547850e8909e";
            result["Mat_Thatch_01_Snow"]="de7399bd5c3ab024f92b90c64835eb10";
            result["Mat_Wood_Kit_02"]="b779cf50ecaa50e4a9d5dfba948132fb";
            result["Mat_WoodenBeams_01"]="49d3cf399debca640a05d61c9aa2660b";
            foreach(var row in NativeLibrary.Rows)
                if(row.kind=="Material" && (ConstructionName(row.name) || row.name.IndexOf("Window",StringComparison.OrdinalIgnoreCase)>=0 || row.name.IndexOf("Metal",StringComparison.OrdinalIgnoreCase)>=0) && !result.ContainsKey(row.name))
                    result[row.name]=row.guid;
            IndexNames();
            foreach(var pair in catalogNames) {
                if(pair.Value!=null && pair.Value.EndsWith(".mat",StringComparison.OrdinalIgnoreCase) &&
                    ConstructionName(pair.Key) && !result.ContainsKey(pair.Key)) result.Add(pair.Key,pair.Value);
            }
            foreach(var m in Resources.FindObjectsOfTypeAll<Material>())
                if(m && ConstructionName(m.name) && !result.ContainsKey(m.name)) result.Add(m.name,m.name);
            return result;
        }
        internal static string FindPrefabGuids(string text) {
            if(string.IsNullOrEmpty(text) || text.Trim().Length<3) return "Enter at least three characters of the asset name.";
            text=text.Trim();
            var rows=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var item in LodgeAsset.Catalog)
                if(item.name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0) rows.Add(item.guid+"  "+item.name);
            foreach(var locator in Addressables.ResourceLocators) foreach(var key in locator.Keys) {
                string guid=key as string;
                if(!LodgeEditor.IsGuid(guid)) continue;
                IList<IResourceLocation> list;
                if(!locator.Locate(guid,typeof(GameObject),out list)) continue;
                foreach(var location in list) {
                    var path=location.InternalId+" "+location.PrimaryKey;
                    if(path.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0) rows.Add(guid+"  "+path);
                }
                if(rows.Count>=40) break;
            }
            return rows.Count==0 ? "No named addressable matches." : string.Join("\n",new List<string>(rows).ToArray());
        }
        static bool ConstructionName(string name) {
            string n=name.ToLowerInvariant();
            return n.Contains("wood") || n.Contains("timber") || n.Contains("thatch") || n.Contains("stone") || n.Contains("plank");
        }
        internal void RetryResident() {
            if(waiting.Count==0 || Time.unscaledTime<nextRetry) return;
            nextRetry=Time.unscaledTime+5f;
            foreach(var mat in Resources.FindObjectsOfTypeAll<Material>()) {
                List<Action<Object>> callbacks;
                if(!waiting.TryGetValue(mat.name,out callbacks)) continue;
                waiting.Remove(mat.name); resident[mat.name]=mat;
                foreach(var callback in callbacks) callback(mat);
            }
        }
        internal void MeshAsset(string guid,string name,Action<Mesh> apply,Action<string> error=null) {
            bool bedside=guid=="8d5b8bb475203bd44a6a0867b3174b9f" && name=="Mesh_Candle_Small_01";
            var exact=Find(guid,typeof(Mesh));
            Action reject=delegate {
                string reason="No unambiguous matching mesh for "+name+" ("+guid+")";
                LodgePlugin.Log.LogWarning(reason); if(error!=null) error(reason);
            };
            if(exact!=null || Find(name,typeof(Mesh))!=null) {
                Get<Mesh>(guid,name,delegate(Mesh mesh) {
                    if(NativeModels.Matches(mesh,name,-1,-1) || (bedside && exact!=null && mesh && mesh.vertexCount>0)) apply(mesh); else reject();
                },error);
                return;
            }
            Mesh match=null;
            foreach(var mesh in Resources.FindObjectsOfTypeAll<Mesh>()) {
                if(!NativeModels.Matches(mesh,name,-1,-1)) continue;
                if(match && match!=mesh) {match=null;break;}
                match=mesh;
            }
            if(match) {apply(match);return;}
            Get<GameObject>(guid,name,delegate(GameObject model) {
                var candidates=new HashSet<Mesh>();
                var parts=model.GetComponentsInChildren<MeshFilter>(true);
                foreach(var part in parts)
                    if(NativeModels.Matches(part.sharedMesh,name,-1,-1)) candidates.Add(part.sharedMesh);
                foreach(var part in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if(NativeModels.Matches(part.sharedMesh,name,-1,-1)) candidates.Add(part.sharedMesh);
                if(candidates.Count==1) foreach(var mesh in candidates) apply(mesh);
                else if(bedside && candidates.Count==0 && parts.Length==1 && parts[0].sharedMesh &&
                    parts[0].sharedMesh.vertexCount>0 && (model.name==name || Find(guid,typeof(GameObject))!=null))
                    apply(parts[0].sharedMesh);
                else reject();
            },error);
        }
        internal void PersistentMaterial(string guid,Action<Material> apply,Action<string> fail) {
            dependencies.MaterialAsset(guid,delegate(Material mat) {
                if(!mat) {fail("No recoverable material for "+guid+". "+dependencies.Details(guid,typeof(Material)));return;}
                materialKeys[mat]="asset:"+guid;apply(mat);
            });
        }
        readonly NativeModels dependencies=new NativeModels();
        internal void Get<T>(string guid,string name,Action<T> apply,Action<string> error=null) where T:Object {
            var row=NativeLibrary.Record(guid);
            if(row!=null && Find(guid,typeof(T))==null && Find(row.path,typeof(T))==null) {
                Action<T> complete=delegate(T obj) {
                    if(!obj) {GetDirect(guid,name,apply,error);return;}
                    var mat=obj as Material;if(mat) materialKeys[mat]="asset:"+guid;
                    apply(obj);
                };
                if(typeof(T)==typeof(GameObject) && row.kind=="Prefab") {
                    dependencies.Model(guid,delegate(GameObject prefab){complete((T)(Object)prefab);});
                } else dependencies.Dependency<T>(row,name,complete);
            } else GetDirect(guid,name,apply,error);
        }
        void GetDirect<T>(string guid,string name,Action<T> apply,Action<string> error=null) where T:Object {
            var known=NativeLibrary.Record(guid);
            var primary=Find(guid,typeof(T));
            if(primary==null && known!=null) primary=Find(known.path,typeof(T));
            Object cached;
            if (primary==null && resident.TryGetValue(name,out cached) && cached && cached is T) { apply((T)cached); return; }
            List<Action<Object>> pending;
            if(primary==null && typeof(T)==typeof(Material) && waiting.TryGetValue(name,out pending)) {
                pending.Add(delegate(Object o){apply((T)o);});
                if(error!=null) error("Native asset still unavailable: "+name+" ("+guid+")");
                return;
            }
            AsyncOperationHandle existing;
            AsyncOperationHandle<T> op;
            string handleKey=typeof(T).FullName+"|"+guid;
            if(handles.TryGetValue(handleKey,out existing) && existing.IsDone && existing.Status==AsyncOperationStatus.Failed) {
                handles.Remove(handleKey);Addressables.Release(existing);
            }
            if (handles.TryGetValue(handleKey,out existing)) op=existing.Convert<T>();
            else {
                IResourceLocation loc=primary;
                if (loc==null) loc=Find(name,typeof(T));
                if (loc==null) {
                    IndexNames();
                    string path;
                    if(catalogNames.TryGetValue(name,out path) && path!=null) loc=Find(path,typeof(T));
                }
                if (loc==null) {
                    // Some dependencies have no standalone key but are resident in a loaded bundle.
                    foreach (T asset in Resources.FindObjectsOfTypeAll<T>()) {
                        var go=asset as GameObject;
                        if (go && go.scene.IsValid()) continue;
                        if (asset.name==name) { resident[name]=asset; apply(asset); return; }
                    }
                    if(typeof(T)==typeof(Material)) {
                        waiting[name]=new List<Action<Object>>{delegate(Object o){apply((T)o);}};
                    }
                    string message="Unresolved native asset "+name+" ("+guid+")";
                    LodgePlugin.Log.LogWarning(message);
                    if(error!=null) error(message);
                    return;
                }
                op=Addressables.LoadAssetAsync<T>(loc);
                handles.Add(handleKey,op);
            }
            Action<AsyncOperationHandle<T>> completed=delegate(AsyncOperationHandle<T> h) {
                if (disposed) return;
                if (h.Status!=AsyncOperationStatus.Succeeded || !h.Result) {
                    string message="Could not load "+name+" ("+guid+"): "+h.OperationException;
                    LodgePlugin.Log.LogWarning(message); if(error!=null) error(message);
                    return;
                }
                var material=h.Result as Material;
                if(material && HasMaterialKey(guid)) materialKeys[material]="asset:"+guid;
                apply(h.Result);
            };
            if (op.IsDone) completed(op); else op.Completed+=completed;
        }
        internal static bool HasMaterialKey(string key) { return Find(key,typeof(Material))!=null; }
        static IResourceLocation Find(string key,Type type) {
            foreach (var locator in Addressables.ResourceLocators) {
                IList<IResourceLocation> locations;
                if (locator.Locate(key,type,out locations) && locations.Count>0) return locations[0];
            }
            return null;
        }
        public void Dispose() {
            disposed=true; dependencies.Dispose();
            foreach(var op in handles.Values) if(op.IsValid()) Addressables.Release(op);
            handles.Clear(); waiting.Clear(); resident.Clear(); catalogNames.Clear();
        }
    }
}
