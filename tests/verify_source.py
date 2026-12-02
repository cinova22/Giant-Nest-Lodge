"""Offline regression checks. Optional arguments: 0.9.6 source ZIP and an unchanged approved ground-window layout."""
import argparse
import copy
import hashlib
import json
import math
import re
import struct
from pathlib import Path
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src"
KNOWN = {-1: "add/89bd25df23ff45598bc0ade18e7f3c23", 1: "add/b7f1d49850e24f759cffa453b7a20708"}
PANE = (0.000000111127143, -1.09913087, -0.0587643534)
PANE_SCALE = (0.932202041, 0.5671542, 0.5)
ROOT_SCALE = (0.9103141, 0.8352172, 1)


def source(name):
    return (SRC / (name + ".cs")).read_text(encoding="utf8")


def xyz(node, field):
    return tuple(node[field][k] for k in "xyz")


def named_target(sign):
    return "shell/Ground%20Window%20" + ("West" if sign < 0 else "East") + "[0]"


def inspect_upgrade(path):
    # Independent data-level check for the two supplied identities. The plugin also
    # tests its C# migration with an alternate ID before applying the first layout.
    original = path.read_bytes()
    layout = json.loads(original)
    rows = layout["nodes"]
    assert len({r["id"] for r in rows}) == len(rows)
    migrated = copy.deepcopy(rows)
    changed = []
    for sign, old in KNOWN.items():
        parent = next(r for r in rows if r["id"] == old)
        pane = next(r for r in rows if r["id"] == old + "/Window[0]")
        assert parent["added"] and parent["asset"] == "assembly09/attic-window"
        assert math.dist(xyz(parent, "pos"), (sign * 3.899994, 2.5, 3.5)) < 1e-6
        assert math.dist(xyz(parent, "scale"), ROOT_SCALE) < 1e-6
        assert math.dist(xyz(pane, "pos"), PANE) < 1e-7
        assert math.dist(xyz(pane, "scale"), PANE_SCALE) < 1e-7
        assert parent["rot"]["y"] > 0 and parent["rot"]["w"] * sign < 0
        target = named_target(sign)
        for n in migrated:
            if n["id"] == old or n["id"].startswith(old + "/"):
                changed.append(n["id"])
                n.update(id=target + n["id"][len(old):], added=False, asset=None)
            if n.get("parent") == old or (n.get("parent") or "").startswith(old + "/"):
                n["parent"] = target + n["parent"][len(old):]
    assert len(changed) == 4
    assert len({r["id"] for r in migrated}) == len(rows)
    for before, after in zip(rows, migrated):
        if before["id"] not in changed:
            assert before == after
        else:
            for key in before.keys() - {"id", "asset", "added", "parent"}:
                assert before[key] == after[key]
    stash_fixture(rows)
    assert original == path.read_bytes()
    print(f"Layout fixture: {len(rows)} rows, 4 adopted, {len(rows)-4} identical. Input SHA256 {hashlib.sha256(original).hexdigest()}")


def stash_fixture(existing):
    holder = ("prop/a14276bc84b459e4ba05d09e73cf24ab/Item_Chest_01%28Clone%29[0]/"
              "Chest%2003%20%C2%B7%20stash%20finish[0]")
    material = 8
    def migrate(rows):
        result = []
        for row in copy.deepcopy(rows):
            if row["id"] == holder and not row.get("added") and row["changes"] & material:
                row["changes"] &= ~material
                row["materials"] = None
                if row["changes"] == 0:
                    continue
            result.append(row)
        return result

    # An independent schema-1 data fixture. The plugin exercises its actual codec on startup.
    assert holder in source("LodgeEditor")
    prefix = [row for row in existing if row["id"] != holder]
    old = {"id": holder, "changes": material, "materials": ["old"]}
    child = dict(old, id=holder + "/Body[0]")
    assert migrate(prefix + [old, child]) == prefix + [child]
    mixed = dict(old, changes=material | 1, pos=dict(x=1, y=0, z=0), parent="@room")
    expected = dict(mixed, changes=1, materials=None)
    result = migrate(prefix + [mixed, child])
    assert result == prefix + [expected, child]
    assert migrate(result) == result
    assert mixed["materials"] == ["old"] and mixed["changes"] == 9
    print("Independent stash fixture: finish-only, mixed pose, adjacent child and second pass passed.")


def regressions(path):
    with ZipFile(path) as archive:
        def old(name):
            return archive.read("GiantNestLodge/src/" + name)
        for name in ["LocationPose", "NativeArt", "LodgeHierarchy", "LodgePicking", "LodgeArrival", "LodgeScene", "LodgeTextures", "LodgeFinishes", "LodgeServices", "LodgeWindows", "LodgeUse", "LodgeCollision", "LodgeGroups", "NativeFurniture", "LodgeInput"]:
            assert old(name + ".cs") == (SRC / (name + ".cs")).read_bytes(), name
        for name, start, end in [
            ("LodgeRendering", "internal static Dictionary<Transform,SortedSet<string>> Inspect", None),
            ("LodgePlugin", "internal void ThroughDoor", "void CancelTravel"),
            ("LodgePlugin", "void FinishExit", "void EnsureExterior"),
            ("LodgeEditor", "static void MigrateGroundWindows", "        void Queue("),
            ("NativeGeometry", "internal NativeGeometry Slice", "internal int Index"),
            ("NativeGeometry", "internal Mesh Approved", "return m;"),
            ("MeshWorkshop", "internal void Build(", "internal void Materials("),
            ("LayoutFile", "internal static void Activate(", None),
        ]:
            def portion(text):
                section = text.split(start, 1)[1]
                return section.split(end, 1)[0] if end else section
            assert portion(old(name + ".cs").decode()) == portion(source(name)), name
        assert old("LodgeCollision.cs").decode()==source("LodgeCollision")
        for name, first, last in [
            ("LodgeUse","public bool StartInteraction","public void FinishInteraction"),
            ("NativeFurniture","const string chestMesh=", "static bool ChestPart"),
        ]:
            def normalized(text):
                return text.split(first,1)[1].split(last,1)[0].replace("visual.solid=solid; visual.prompt=skin; visual.Fit(); ","")
            assert normalized(old(name+".cs").decode())==normalized(source(name)),name
        assert old("NativeIndex.tsv") == (SRC / "NativeIndex.tsv").read_bytes()
    print("Baseline: gameplay transition, storage action component, Drake linkage, mip requests, finish system, layout commit, extraction and index comparisons passed.")


def check_sources():
    installer = (ROOT / "Install.cmd").read_text()
    manifest = re.search(r"foreach\(\$n in (.*?)\)\{\$f=Get-Item", installer)[1]
    assert set(re.findall(r"'(\w+)'", manifest)) == {p.stem for p in SRC.glob("*.cs")}
    assert "GiantNest.NativeIndex" in installer and "UnityExplorer|UniverseLib" in installer
    all_code = "\n".join(p.read_text() for p in SRC.glob("*.cs"))
    assert not re.search(r"using (UnityExplorer|UniverseLib)[.;]|Time\.timeScale\s*=", all_code)
    for name in ("LodgePanel", "LodgeHierarchy", "LodgeBrowser", "LodgePicking"):
        assert not re.search(r"GUILayout\.(Begin|End)(Horizontal|Vertical|ScrollView)", source(name))
    for text in ["ScrollLock", "AllMaps", "GetKeyDown", "releaseFrame"]:
        assert text in source("LodgePicking")
    assert "Advanced inspection (UnityExplorer)" in source("LodgePanel")
    assets = dict(line.split("\t", 1) for line in (SRC / "NativeIndex.tsv").read_text().splitlines())
    assert len(assets) == 11094
    for key, expected in [
        ("921567e0cb7477d4eb60de2c47a78cbc", "Mesh_Prop_Chest_03.fbx"),
        ("52a1e1c90e787bf4dab195b71695fac8", "Mat_Prop_Chest_03_Stash.mat"),
        ("de414e49fdd81884f9c69da1ceb0e9b2", "Item_Chest_03.prefab"),
        ("056df46493389114e99eaabe3c2d4187", "Mesh_Item_Sketchbook_01.fbx"),
        ("975b52a5d2a76f245925cb4767f81117", "Mat_Female_Body_Nest_Blood.mat"),
    ]:
        assert assets[key].endswith("/" + expected)
    assert "worldToLocalMatrix*(Matrix4x4)d.LocalToWorld" in source("NativeFurniture")
    assert "ProcessEndFrame" not in source("LodgeInput") and '"SetCursor"),"NativeCursor"' in source("LodgeInput")
    assert 'Cursor.SetCursor(null,Vector2.zero,CursorMode.Auto)' in source("LodgePicking")
    assert 'lower.Contains("unresolved")' not in source("LodgePanel")
    editor=source("LodgeEditor")
    assert editor.index("LayoutStore.Activate(json,stamp,file)") < editor.index("LayoutStore.Verify(File.ReadAllText(LayoutStore.Active),file)") < editor.index('Report("Exported "')
    assert 'No matching' not in source("LodgePanel")
    assert "Waiting" in editor and 'was not fully applied: "+reason,Outcome.Warning' in editor
    sample=re.findall(r'"([0-9a-f]{32})"',source("LodgeCoverage"))
    assert len(set(sample))==len(sample)==18 and all(key in assets for key in sample)
    assert "RetrieveMobItemsInstance" in source("NativeLibrary") and "Prefab_Weapon_Spyglass" not in source("NativeLibrary")
    assert "bundle.Contains(path)" in source("NativeDependencies")
    assert source("NativeFurniture").count("hero.Storage.Open()") == 1
    assert "h.Storage.Open()" not in source("LodgeBuilder")
    assert "Collision=512" in source("LayoutFile") and "groundWindowDefaults" in source("LayoutFile")
    assert "TestWindowMigration();" in source("LodgeEditor")
    assert all(k in source("LodgeEditor") for k in KNOWN.values())
    assert "new Vector3(1.11127143e-7f,-1.09913087f,-.0587643534f)" in source("LodgeWindows")
    assert "PreviewMesh(CurrentDesign(true))" in source("LodgeBrowser")
    assert "ed.PlaceNew(CurrentDesign().Key())" in source("LodgeBrowser")
    assert 'if(failed.Count!=0)' not in editor[editor.index('void ExportChecked()'):editor.index('public void Diagnose()')]
    assert 'n.WithLiveFields(live)' in editor
    assert all(k in source("LodgePanel") for k in ['"Diagnose"', 'ed.RetryRow(row)', 'ed.DiscardRow(row)'])
    assert 'TestStashMigration();' in editor and 'row.id!=LegacyStashFinish' in editor
    assert 'Pose|Parent' in source("LayoutFile")
    assert 'unique.Count==1' not in source("NativeLibrary") and 'if(unqualified && refs.Count==1)' not in source("NativeLibrary")
    assert 'GetOriginalMaterials()' in source("NativeDependencies")
    assert 'Untested\\tUntested\\tUntested' in source("LodgeCoverage")
    assert 'if(!child.root)' not in source("LodgeHierarchy") and 'ChildRows(ed,id,depth+1,searching && !direct)' in source("LodgeHierarchy")
    assert 'LodgeCollision.ReadPositions(mesh,refine' in source("LodgePicking")
    assert 'GetComponentsInChildren<SkinnedMeshRenderer>(false)' in source("LodgePicking")
    assert 'GUIUtility.ExitGUI()' not in all_code
    assert 'InteractionObject>().extendRaycast=false' in source("NativeFurniture")
    assert 'before-1.0.0' in source("LodgePlugin")
    # Sparse indices, nonzero base vertex, and both index-buffer widths.
    for fmt in ("H", "I"):
        indices = (0, 1, 2, 7, 7, 7, 0, 2, 1)
        data = struct.pack("<" + fmt * len(indices), *indices)
        size = struct.calcsize(fmt)
        triangles = []
        for start, count, base in [(0, 3, 0), (6, 3, 3)]:
            for j in range(count):
                triangles.append(base + struct.unpack_from("<" + fmt, data, (start+j)*size)[0])
        assert triangles == [0, 1, 2, 3, 5, 4]
    print("Source manifest, dependency boundaries, codec wiring, native identifiers, window constants and collision index fixtures passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--baseline", type=Path)
    parser.add_argument("--approved-layout", type=Path)
    args = parser.parse_args()
    check_sources()
    if args.baseline:
        regressions(args.baseline)
    if args.approved_layout:
        inspect_upgrade(args.approved_layout)
