using System;
using System.Collections.Generic;
using System.Reflection;
using Awaken.ECS.DrakeRenderer.Authoring;
using UnityEngine;

namespace GiantNestLodge {
    // Only visible lodge hierarchies contribute. Each scene holds one claim per texture.
    sealed class LodgeTextures : IDisposable {
        sealed class Claim {
            internal int users, prior, written;
            internal bool changed;
        }
        static readonly Dictionary<Texture2D,Claim> shared=new Dictionary<Texture2D,Claim>();
        static readonly FieldInfo indices=typeof(DrakeRendererLoadingManager).GetField("_materialKeyToIndex",BindingFlags.Instance|BindingFlags.NonPublic);
        static readonly FieldInfo overrides=typeof(DrakeMeshRenderer).GetField("_runtimeOverrideMaterials",BindingFlags.Instance|BindingFlags.NonPublic);
        readonly HashSet<Texture2D> held=new HashSet<Texture2D>();
        readonly HashSet<Material> materials=new HashSet<Material>();
        readonly HashSet<Texture2D> wanted=new HashSet<Texture2D>();
        float next;
        int level=-1, drakeCount, lodCount;
        internal void Refresh(GameObject root,List<Transform> detached,int requested) {
            if(!root) return;
            if(requested!=level) { Dispose(); level=requested; next=0; }
            if(level<0 || Time.unscaledTime<next) return;
            next=Time.unscaledTime+2;
            materials.Clear(); wanted.Clear(); drakeCount=0; lodCount=0;
            Collect(root);
            foreach(var view in detached) if(view && !view.IsChildOf(root.transform)) Collect(view.gameObject);
            foreach(var mat in materials) foreach(var property in mat.GetTexturePropertyNameIDs()) {
                var tex=mat.GetTexture(property) as Texture2D;
                if(tex && tex.streamingMipmaps) wanted.Add(tex);
            }
            foreach(var tex in held) if(!wanted.Contains(tex)) Release(tex);
            held.IntersectWith(wanted);
            foreach(var tex in wanted) if(held.Add(tex)) {
                Claim c;
                if(!shared.TryGetValue(tex,out c)) {
                    int prior=tex.requestedMipmapLevel;
                    int target=Mathf.Min(level,tex.mipmapCount-1);
                    if(prior>=0 && prior<tex.mipmapCount) target=Mathf.Min(target,prior);
                    c=new Claim{prior=prior,written=target,changed=prior!=target};
                    shared.Add(tex,c);
                    tex.requestedMipmapLevel=target;
                }
                c.users++;
            }
        }
        void Collect(GameObject root) {
            foreach(var r in root.GetComponentsInChildren<Renderer>(false)) {
                if(!r.enabled) continue;
                foreach(var mat in r.sharedMaterials) if(mat) materials.Add(mat);
            }
            lodCount+=root.GetComponentsInChildren<LODGroup>(false).Length+root.GetComponentsInChildren<DrakeLodGroup>(false).Length;
            var manager=DrakeRendererManager.Instance;
            var loader=manager==null ? null : manager.LoadingManager;
            var map=loader==null || indices==null ? null : indices.GetValue(loader) as Dictionary<string,ushort>;
            foreach(var mesh in root.GetComponentsInChildren<DrakeMeshRenderer>(false)) {
                var direct=overrides==null ? null : overrides.GetValue(mesh) as Material[];
                if(direct!=null) foreach(var mat in direct) if(mat) { materials.Add(mat); drakeCount++; }
                var refs=mesh.MaterialReferences;
                if(refs!=null) foreach(var reference in refs) {
                    var mat=reference==null ? null : reference.Asset as Material;
                    if(mat) materials.Add(mat);
                }
            }
            foreach(var slots in root.GetComponentsInChildren<LodgeDrakeSlots>(false)) {
                if(map==null || slots.keys==null) continue;
                foreach(string key in slots.keys) {
                    Material material; string loadedKey; ushort index;
                    if(!string.IsNullOrEmpty(key) && map.TryGetValue(key,out index) &&
                        loader.TryGetLoadedMaterial(index,out loadedKey,out material) && material) {
                        materials.Add(material); drakeCount++;
                    }
                }
            }
        }
        internal string Summary() {
            int pending=0;
            foreach(var tex in held) if(tex && tex.loadedMipmapLevel>level) pending++;
            return "Mip target "+level+", "+held.Count+" textures, "+pending+" below target, "+drakeCount+" loaded Drake slots, "+lodCount+" LOD groups.";
        }
        static void Release(Texture2D tex) {
            var c=shared[tex];
            if(--c.users>0) return;
            shared.Remove(tex);
            if(!tex || !c.changed || tex.requestedMipmapLevel!=c.written) return;
            if(c.prior>=0 && c.prior<tex.mipmapCount) tex.requestedMipmapLevel=c.prior;
            else tex.ClearRequestedMipmapLevel();
        }
        public void Dispose() {
            foreach(var tex in held) Release(tex);
            held.Clear(); wanted.Clear(); materials.Clear(); drakeCount=lodCount=0;
        }
    }
}
