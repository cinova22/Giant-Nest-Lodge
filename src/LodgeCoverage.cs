using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GiantNestLodge {
    public sealed partial class LodgePanel {
        // Deliberate regression sample; this is not a random estimate of catalogue coverage.
        static readonly string[] sample={
            "fa2717552811b084bb49c2db2c9d9bc8","ada9789761584fe45981acb27b604647",
            "4939128004ea9284480f5ea38d524715","e5bfa9db91ce56049973958831f5c3d0",
            "9d259e35352d2984b89bea8dd754cadc","a725e3e05a8cf4844a76908ecd48fd0c",
            "de414e49fdd81884f9c69da1ceb0e9b2","52a1e1c90e787bf4dab195b71695fac8",
            "5af1667503ef12c42817ae364c04284f","ba1ccb20e674929419779d57e985263d",
            "056df46493389114e99eaabe3c2d4187","d37b5538c5e994f4b86295d228847b35",
            "975b52a5d2a76f245925cb4767f81117","f2e4b2e86f6231a44b17ce140d14b9df",
            "e1d33ae542b19264988a1098a0e79403","df4ba7ff9a8901b45af198d408fcccef",
            "da6df68b2be849b44bee2819d59d88a5","ab67e80480a22b5438f7d954f9960218"
        };
        bool sampling;
        string probeProgress="";
        void DrawCoverage() {
            if(!sampling && ActionButton("Test 18 representative native references")) {
                sampling=true;StartCoroutine(ProbeSample());
            }
            if(probeProgress.Length>0) GUILayout.Label(probeProgress);
        }
        IEnumerator ProbeSample() {
            var site=shown;
            var rows=new List<string>{"GUID\tKind\tPath\tResolution only\tEvidence\tPreview\tPlacement\tCold restart"};
            int successes=0, alternatives=0;
            try {
                foreach(var guid in sample) {
                    if(shown!=site || site==null) break;
                    var row=NativeLibrary.Record(guid);
                    if(row==null) {rows.Add(guid+"\t\t\tMissing index entry\t\tUntested\tUntested\tUntested");continue;}
                    probeProgress="Testing "+rows.Count+"/"+sample.Length+" · "+row.name;
                    string state=null,detail="";
                    using(var loader=new NativeModels()) {
                        try {
                            if(row.kind=="Material") loader.MaterialAsset(guid,delegate(Material mat){
                                state=mat ? "Material loaded" : "Unavailable";
                                detail=mat ? mat.name+" · "+loader.Details(guid,typeof(Material)) : loader.Details(guid,typeof(Material));
                            });
                            else if(row.kind=="Model") loader.Mesh(guid,row.name,-1,-1,delegate(Mesh mesh){
                                state="Geometry loaded";detail=mesh.name+" · "+mesh.vertexCount+" vertices · "+loader.Details(guid,typeof(Mesh));
                            },delegate(string why){state="Unavailable";detail=why;});
                            else loader.Model(guid,delegate(GameObject prefab){
                                state=prefab ? "Prefab loaded" : "Unavailable";detail=loader.Details(guid,typeof(GameObject));
                                var companion=!prefab ? NativeLibrary.CompanionMesh(row) : null;
                                if(companion!=null) {
                                    state=null;
                                    string raw=detail;
                                    loader.Mesh(companion.guid,companion.name,-1,-1,delegate(Mesh m) {
                                        state="Companion geometry loaded";
                                        detail="Prefab container unavailable. "+raw+" · "+m.name+" via "+companion.guid+" · "+loader.Details(companion.guid,typeof(Mesh));
                                    },delegate(string why){state="Unavailable";detail=raw+" · Companion: "+why;});
                                }
                                if(prefab) {
                                    if(!string.Equals(prefab.name,row.name,StringComparison.OrdinalIgnoreCase)) state="Template visual loaded";
                                    string reason;
                                    bool decorative=LodgeEditor.IsDecoration(prefab,out reason,true);
                                    detail+=" · "+prefab.name+" · "+(decorative ? "decoration policy accepts prefab" : reason)+" · "+
                                        prefab.GetComponentsInChildren<MeshFilter>(true).Length+" mesh filters, "+
                                        prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length+" skinned, "+
                                        prefab.GetComponentsInChildren<Awaken.ECS.DrakeRenderer.Authoring.DrakeMeshRenderer>(true).Length+" Drake";
                                }
                            });
                        } catch(Exception ex) {state="Error";detail=ex.GetBaseException().Message;}
                        float deadline=Time.realtimeSinceStartup+60f;
                        while(state==null && Time.realtimeSinceStartup<deadline && shown==site) yield return null;
                        if(state==null) state=shown==site ? "Timed out" : "Cancelled";
                        if(state=="Companion geometry loaded" || state=="Template visual loaded") alternatives++;
                        else if(state.EndsWith("loaded",StringComparison.Ordinal)) successes++;
                        if(loader.Trace.Length>0) detail+=" · "+loader.Trace;
                        rows.Add(guid+"\t"+row.kind+"\t"+row.path+"\t"+state+"\t"+detail.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ')+"\tUntested\tUntested\tUntested");
                    }
                    yield return null;
                }
                Directory.CreateDirectory(LayoutStore.DirectoryPath);
                string file=Path.Combine(LayoutStore.DirectoryPath,"native-sample-"+LayoutStore.Stamp()+".tsv");
                File.WriteAllLines(file,rows.ToArray());
                probeProgress=successes+" requested assets loaded, "+alternatives+" alternatives, "+(rows.Count-1)+" tested · "+file;
            } finally {sampling=false;}
        }
    }
}
