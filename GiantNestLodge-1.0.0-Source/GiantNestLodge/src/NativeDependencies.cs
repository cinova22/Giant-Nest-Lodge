using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace GiantNestLodge {
    internal static partial class NativeLibrary {
        static readonly Dictionary<string,List<NativeRecord>> families=new Dictionary<string,List<NativeRecord>>(StringComparer.OrdinalIgnoreCase);
        static string Family(NativeRecord r) {
            string dir=Path.GetDirectoryName(r.path).Replace('\\','/');
            string stem=r.name;
            foreach(var prefix in new[]{"Mat_","Mesh_","Prefab_"})
                if(stem.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) {stem=stem.Substring(prefix.Length);break;}
            return (Path.GetDirectoryName(dir)??dir)+"/"+stem;
        }
        static void IndexFamily(NativeRecord r) {
            string key=Family(r);
            List<NativeRecord> list;
            if(!families.TryGetValue(key,out list)) families[key]=list=new List<NativeRecord>();
            list.Add(r);
        }
        internal static List<IResourceLocation> BundleOwners(NativeRecord record) {
            var owners=new List<IResourceLocation>(); List<NativeRecord> family;
            if(!families.TryGetValue(Family(record),out family)) return owners;
            family=new List<NativeRecord>(family);
            // An FBX can have a typed Mesh location even if its model has no address.
            // Start the bounded dependency walk from the requested asset itself.
            if(record.kind=="Model") {
                var direct=Location(record.guid,typeof(Mesh))??Location(record.path,typeof(Mesh));
                if(direct!=null && direct.HasDependencies) owners.Add(direct);
            }
            if(record.guid=="921567e0cb7477d4eb60de2c47a78cbc" || record.guid=="de414e49fdd81884f9c69da1ceb0e9b2")
                family.Add(Record("52a1e1c90e787bf4dab195b71695fac8"));
            // Rank neighbours using metadata only. This also works for one-off materials
            // with no same-stem FBX or prefab (common for character skins and housing sets).
            string directory=record.path.Substring(0,record.path.LastIndexOf('/')+1);
            string region=directory;
            foreach(string segment in new[]{"/Materials/","/Meshes/","/Prefabs/"}) {
                int split=directory.IndexOf(segment,StringComparison.OrdinalIgnoreCase);
                if(split>0) {region=directory.Substring(0,split+1);break;}
            }
            var tokens=new HashSet<string>(record.name.Split('_'),StringComparer.OrdinalIgnoreCase);
            var neighbours=new List<KeyValuePair<int,NativeRecord>>();
            foreach(var row in Rows) {
                if(row==record || family.Contains(row) || !row.path.StartsWith(region,StringComparison.OrdinalIgnoreCase)) continue;
                int score=0;
                foreach(var token in row.name.Split('_')) if(token.Length>=3 && tokens.Contains(token) &&
                    !string.Equals(token,"Mat",StringComparison.OrdinalIgnoreCase) && !string.Equals(token,"Mesh",StringComparison.OrdinalIgnoreCase)) score++;
                if(row.path.StartsWith(directory,StringComparison.OrdinalIgnoreCase)) score+=2;
                if(score>0) neighbours.Add(new KeyValuePair<int,NativeRecord>(score,row));
            }
            neighbours.Sort(delegate(KeyValuePair<int,NativeRecord> a,KeyValuePair<int,NativeRecord> b) {
                int cmp=b.Key.CompareTo(a.Key);return cmp!=0 ? cmp : string.CompareOrdinal(a.Value.path,b.Value.path);
            });
            // Referencing prefabs can expose Kandra material slots even when the
            // material itself has no address. Reserve two of the eight owner probes.
            if(record.kind=="Material") foreach(var ranked in neighbours) {
                var candidate=ranked.Value;
                if(candidate.kind!="Prefab") continue;
                var location=Location(candidate.guid,typeof(GameObject))??Location(candidate.path,typeof(GameObject));
                if(location!=null && location.HasDependencies && !owners.Contains(location)) owners.Add(location);
                if(owners.Count==2) break;
            }
            foreach(var ranked in neighbours) family.Add(ranked.Value);
            foreach(var row in family) {
                if(row==null || owners.Count>=8) break;
                Type type=row.kind=="Material" ? typeof(Material) : typeof(GameObject);
                var location=Location(row.guid,type)??Location(row.path,type);
                if(location!=null && location.HasDependencies && !owners.Contains(location)) owners.Add(location);
            }
            return owners;
        }
        // When the exact project path is already mounted, find a managed owner for
        // that bundle. Inspect catalogue metadata in slices. Never unload a game bundle
        // directly or keep a borrowed asset after releasing its addressable owner.
        internal static IEnumerator MountedOwner(string path,Func<bool> cancelled,
            Action<IResourceLocation,IResourceLocation> finish) {
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var bundle in AssetBundle.GetAllLoadedAssetBundles())
                if(bundle && !bundle.isStreamedSceneAssetBundle && bundle.Contains(path)) names.Add(bundle.name);
            if(names.Count==0) {finish(null,null);yield break;}
            int scanned=0;
            var visited=new HashSet<IResourceLocation>();
            var locators=new List<UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator>(Addressables.ResourceLocators);
            foreach(var locator in locators) foreach(var key in locator.Keys) {
                if(cancelled()) yield break;
                if(++scanned%128==0) yield return null;
                IList<IResourceLocation> locations;
                if(!locator.Locate(key,typeof(UnityEngine.Object),out locations) || locations==null) continue;
                foreach(var owner in locations) {
                    if(!visited.Add(owner) || !owner.HasDependencies || owner.ResourceType==null ||
                        !typeof(UnityEngine.Object).IsAssignableFrom(owner.ResourceType)) continue;
                    foreach(var dep in owner.Dependencies) {
                        if(dep.ResourceType==null || !typeof(IAssetBundleResource).IsAssignableFrom(dep.ResourceType)) continue;
                        var options=dep.Data as AssetBundleRequestOptions;
                        if((options!=null && names.Contains(options.BundleName)) || names.Contains(dep.PrimaryKey) ||
                            names.Contains(Path.GetFileName(dep.InternalId))) {finish(owner,dep);yield break;}
                    }
                }
            }
            finish(null,null);
        }
        // Read locator metadata on request. Only native GUID keys with an explicit
        // art path can be presented as named new catalogue entries.
        internal static IEnumerator Discover(Action<int> complete) {
            int added=0, count=0;
            foreach(var locator in Addressables.ResourceLocators) foreach(var key in locator.Keys) {
                if(++count%96==0) yield return null;
                string guid=key as string;
                if(LodgeEditor.IsGuid(guid) && !byGuid.ContainsKey(guid) && DiscoverOne(locator,guid)!=null) added++;
            }
            complete(added);
        }
        static NativeRecord DiscoverOne(UnityEngine.AddressableAssets.ResourceLocators.IResourceLocator locator,string guid) {
            IList<IResourceLocation> locations;
            if(!locator.Locate(guid,typeof(UnityEngine.Object),out locations) || locations==null) return null;
            string path=null,kind=null; bool ambiguous=false;
            foreach(var loc in locations) {
                foreach(string candidate in new[]{loc.InternalId,loc.PrimaryKey}) {
                    if(candidate==null || !candidate.StartsWith("Assets/3DAssets/",StringComparison.OrdinalIgnoreCase)) continue;
                    string ext=Path.GetExtension(candidate).ToLowerInvariant();
                    if(ext!=".fbx" && ext!=".prefab" && ext!=".mat") continue;
                    if(path!=null && !string.Equals(path,candidate,StringComparison.OrdinalIgnoreCase)) ambiguous=true;
                    path=candidate; kind=ext==".mat" ? "Material" : ext==".fbx" ? "Model" : "Prefab";
                }
            }
            if(path==null || ambiguous) return null;
            var row=new NativeRecord{guid=guid,path=path,kind=kind,name=Path.GetFileNameWithoutExtension(path)};
            byGuid[guid]=row;Rows.Add(row);IndexFamily(row);return row;
        }
    }
    internal sealed partial class NativeModels {
        readonly List<AsyncOperationHandle> dependencyLeases=new List<AsyncOperationHandle>();
        readonly Dictionary<string,UnityEngine.Object> indirect=new Dictionary<string,UnityEngine.Object>();
        // A registered subobject can carry a more precise key than a catalogue
        // GUID. Borrow an already-loaded handle with our own reference count.
        bool RegisteredAsset<T>(NativeRecord row,string meshName,Action<T> done) where T:UnityEngine.Object {
            var runtime=Awaken.ECS.DrakeRenderer.Authoring.DrakeRendererManager.Instance;
            if(runtime==null || (typeof(T)!=typeof(Mesh) && typeof(T)!=typeof(Material))) return false;
            var manager=runtime.LoadingManager;
            var keys=new SortedSet<string>(StringComparer.Ordinal);
            T found=null; AsyncOperationHandle held=default(AsyncOperationHandle);bool ambiguous=false;
            Action<string,AsyncOperationHandle,T> inspect=delegate(string key,AsyncOperationHandle handle,T asset) {
                if(string.IsNullOrEmpty(key)) return;
                int bracket=key.IndexOf('[');
                string baseKey=bracket<0 ? key : key.Substring(0,bracket);
                if(!string.Equals(baseKey,row.guid,StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(baseKey,row.path,StringComparison.OrdinalIgnoreCase)) return;
                if(bracket>=0) keys.Add(key);
                if(!asset || (typeof(T)==typeof(Mesh) ? !Matches(asset as Mesh,meshName,-1,-1) : !Named(asset,row))) return;
                if(found && found!=asset) ambiguous=true;
                found=asset;held=handle;
            };
            if(typeof(T)==typeof(Material)) {
                foreach(var entry in manager.MaterialLoadingData) {
                    var h=entry.loadingHandle;
                    inspect(entry.key,h,h.IsValid() && h.IsDone && h.Status==AsyncOperationStatus.Succeeded ? (T)(UnityEngine.Object)h.Result : null);
                }
            } else {
                foreach(var entry in manager.MeshLoadingData) {
                    var h=entry.loadingHandle;
                    inspect(entry.key,h,h.IsValid() && h.IsDone && h.Status==AsyncOperationStatus.Succeeded ? (T)(UnityEngine.Object)h.Result : null);
                }
            }
            string probe=typeof(T).Name+"|"+row.guid;
            if(found && !ambiguous) {
                Addressables.ResourceManager.Acquire(held);dependencyLeases.Add(held);
                indirect[probe+"|"+meshName]=found;outcomes[probe]="Matched "+found.name+" on the registered Drake asset handle";
                Note(outcomes[probe]);done(found);return true;
            }
            if(keys.Count==0) return false;
            var pending=new Queue<string>(keys);
            Action visit=null;
            visit=delegate {
                if(disposed) return;
                if(pending.Count==0) {BundleDependency(row,meshName,done);return;}
                string key=pending.Dequeue();
                Try<T>(key,delegate(T value) {
                    if(value && (typeof(T)==typeof(Mesh) ? Matches(value as Mesh,meshName,-1,-1) : Named(value,row))) {
                        outcomes[probe]="Matched "+value.name+" on registered subobject "+key;
                        Note(outcomes[probe]);done(value);
                    } else visit();
                });
            };
            visit();return true;
        }
        // Search only dependencies of a directly addressable art-family asset. A related
        // filename locates a candidate bundle; the exact project path selects the asset.
        internal void Dependency<T>(NativeRecord row,string meshName,Action<T> done) where T:UnityEngine.Object {
            if(row==null) {done(null);return;}
            string probe=typeof(T).Name+"|"+row.guid;
            string cache=probe+"|"+meshName;
            UnityEngine.Object cached;
            if(indirect.TryGetValue(cache,out cached) && cached) {done((T)cached);return;}
            if(RegisteredAsset(row,meshName,done)) return;
            BundleDependency(row,meshName,done);
        }
        void BundleDependency<T>(NativeRecord row,string meshName,Action<T> done) where T:UnityEngine.Object {
            string probe=typeof(T).Name+"|"+row.guid,cache=probe+"|"+meshName;
            var owners=NativeLibrary.BundleOwners(row);
            var candidates=new List<KeyValuePair<IResourceLocation,IResourceLocation>>();
            var seen=new HashSet<string>();
            // Breadth first across owners so one large unrelated dependency graph
            // cannot monopolize the probe. Keep the owner lease for successful reads.
            var queue=new Queue<KeyValuePair<IResourceLocation,IResourceLocation>>();
            foreach(var owner in owners) queue.Enqueue(new KeyValuePair<IResourceLocation,IResourceLocation>(owner,owner));
            var expanded=new HashSet<IResourceLocation>();
            while(queue.Count>0 && candidates.Count<24) {
                var pair=queue.Dequeue();
                if(!expanded.Add(pair.Value) || !pair.Value.HasDependencies) continue;
                foreach(var dep in pair.Value.Dependencies) {
                    var nextPair=new KeyValuePair<IResourceLocation,IResourceLocation>(pair.Key,dep);
                    if(dep.ResourceType!=null && typeof(IAssetBundleResource).IsAssignableFrom(dep.ResourceType) &&
                        seen.Add(dep.ProviderId+"|"+dep.InternalId)) candidates.Add(nextPair);
                    if(candidates.Count==24) break;
                    queue.Enqueue(nextPair);
                }
            }
            string primary;outcomes.TryGetValue(probe,out primary);
            int at=0; string detail="No candidate bundle exposed a matching path and type.";
            bool checkedMounted=false;
            Action next=null;
            next=delegate {
                if(disposed) return;
                if(at==candidates.Count && !checkedMounted && LodgePlugin.Instance) {
                    checkedMounted=true;
                    LodgePlugin.Instance.StartCoroutine(NativeLibrary.MountedOwner(row.path.ToLowerInvariant(),()=>disposed,
                        delegate(IResourceLocation mountedOwner,IResourceLocation mountedBundle) {
                            if(disposed) return;
                            if(mountedOwner!=null && seen.Add(mountedBundle.ProviderId+"|"+mountedBundle.InternalId)) {
                                candidates.Add(new KeyValuePair<IResourceLocation,IResourceLocation>(mountedOwner,mountedBundle));
                                Note("Located mounted project path "+row.path+" in "+mountedBundle.PrimaryKey);
                            }
                            next();
                        }));
                    return;
                }
                if(at==candidates.Count) {outcomes[probe]=(primary==null ? "" : primary+" ")+"Inspected "+at+" related bundle locations. "+detail;Note(outcomes[probe]);done(null);return;}
                var candidate=candidates[at++];
                // Keep the owner and all its native dependencies resident through the read.
                var owner=Addressables.LoadAssetAsync<UnityEngine.Object>(candidate.Key);
                owner.Completed+=delegate(AsyncOperationHandle<UnityEngine.Object> held) {
                    if(disposed || held.Status!=AsyncOperationStatus.Succeeded) {Addressables.Release(held);next();return;}
                    var prefab=held.Result as GameObject;
                    if(prefab && typeof(T)==typeof(Material)) {
                        Material found=null; bool ambiguous=false;
                        Action<Material[]> inspect=delegate(Material[] slots) {
                            if(slots==null) return;
                            foreach(var slot in slots) if(slot && slot.name==row.name) {
                                if(found && found!=slot) ambiguous=true;
                                found=slot;
                            }
                        };
                        foreach(var renderer in prefab.GetComponentsInChildren<Renderer>(true)) inspect(renderer.sharedMaterials);
                        // The retail TG.Main member reference is parameterless and returns Material[].
                        // Inspect authored slots only. The template never enters the scene.
                        foreach(var renderer in prefab.GetComponentsInChildren<Awaken.Kandra.KandraRenderer>(true)) {
                            try {inspect(renderer.GetOriginalMaterials());}
                            catch(Exception ex) {detail="Kandra authored slots unavailable: "+ex.GetBaseException().Message;}
                        }
                        if(found && !ambiguous && NativeLibrary.UniqueMaterialName(row)) {
                            dependencyLeases.Add(held);indirect[cache]=found;
                            outcomes[probe]="Resolved unique indexed material from renderer on "+prefab.name+" via "+candidate.Key.PrimaryKey;
                            Note(outcomes[probe]);done((T)(UnityEngine.Object)found);return;
                        }
                    }
                    var lease=Addressables.ResourceManager.ProvideResource<IAssetBundleResource>(candidate.Value);
                    lease.Completed+=delegate(AsyncOperationHandle<IAssetBundleResource> loaded) {
                        Action skip=delegate {Addressables.Release(loaded);Addressables.Release(held);next();};
                        if(disposed || loaded.Status!=AsyncOperationStatus.Succeeded) {skip();return;}
                        try {
                            var bundle=loaded.Result.GetAssetBundle(); string path=row.path.ToLowerInvariant();
                            if(!bundle || bundle.isStreamedSceneAssetBundle) {skip();return;}
                            if(!bundle.Contains(path)) {
                                var direct=NativeLibrary.Location(row.guid,typeof(T));
                                if(direct==null || !object.Equals(direct,candidate.Key) || string.IsNullOrEmpty(direct.InternalId) ||
                                    !bundle.Contains(direct.InternalId)) {skip();return;}
                                path=direct.InternalId;
                            }
                            var request=bundle.LoadAssetWithSubAssetsAsync<T>(path);
                            request.completed+=delegate {
                                T result=null;
                                int best=0;
                                bool ambiguous=false;
                                if(!disposed) foreach(var obj in request.allAssets) {
                                    T match=obj as T;
                                    if(!match) continue;
                                    int rank=1;
                                    if(typeof(T)==typeof(Mesh)) {
                                        if(!Matches(match as Mesh,meshName,-1,-1)) continue;
                                        if(match.name.EndsWith("_LOD0",StringComparison.Ordinal)) rank=2;
                                    } else if(!string.Equals(match.name,row.name,StringComparison.OrdinalIgnoreCase)) continue;
                                    if(rank<best) continue;
                                    if(rank>best) {result=match;best=rank;ambiguous=false;}
                                    else if(result!=match) ambiguous=true;
                                }
                                if(ambiguous) {detail="Multiple matching typed subassets at "+path;skip();return;}
                                if(!result) {skip();return;}
                                dependencyLeases.Add(held); dependencyLeases.Add(loaded); indirect[cache]=result;
                                outcomes[probe]="Resolved exact "+typeof(T).Name+" from "+row.path+" via "+candidate.Key.PrimaryKey;
                                Note(outcomes[probe]);done(result);
                            };
                        } catch(Exception ex) {detail=ex.Message;skip();}
                    };
                };
            };
            next();
        }
    }
}
