namespace GiantNestLodge {
    internal sealed class LodgeAsset {
        internal readonly string group,name,guid,material,materialName;
        LodgeAsset(string category,string key,string label,string mat=null,string matName=null) {
            group=category; guid=key; name=label; material=mat; materialName=matName;
        }
        internal static readonly LodgeAsset[] Catalog={
            new LodgeAsset("Furniture","fa2717552811b084bb49c2db2c9d9bc8","Prefab_Furniture_Forlorn_Shelf_01"),
            new LodgeAsset("Furniture","7d4ea09d35f945a4c9b1a5f484442bf4","Prefab_Furniture_Forlorn_Shelf_02"),
            new LodgeAsset("Furniture","1e79f744caefce54d81f890e44109518","Housing_Visual_Table_02"),
            new LodgeAsset("Furniture","7f4c7b3848bd55b488a40a5207b324f2","Housing_Visual_Chair_01"),
            new LodgeAsset("Furniture","0c354cb7d8a8d114aa4a07b3d0e3fc99","Prop_Furniture_Stool_01"),
            new LodgeAsset("Furniture","aa0bbdb18f92bce47a0aed50a6c43906","SM_Bench_01"),
            new LodgeAsset("Textiles","e5bfa9db91ce56049973958831f5c3d0","Housing_Visual_WallCloth_01"),
            new LodgeAsset("Textiles","b1ca5f2db123ef34cbb47571497cd064","Housing_Visual_WallCloth_03"),
            new LodgeAsset("Textiles","147a76856f9205d49b5e78508fc37009","Housing_Visual_WallCloth_06"),
            new LodgeAsset("Textiles","c9fee592838dba3449cb3220f84c8a26","Housing_Visual_RugSet_01"),
            new LodgeAsset("Textiles","e1d33ae542b19264988a1098a0e79403","Housing_Visual_RugSet_08"),
            new LodgeAsset("Storage","df4ba7ff9a8901b45af198d408fcccef","SM_Crate_01"),
            new LodgeAsset("Storage","18f87c640f5e585468991d79565ed544","Prefab_prop_Item_SmallSack"),
            new LodgeAsset("Storage","7720690fe6b523448b9ed4f7262d432e","Prefab_Prop_Sack_05"),
            new LodgeAsset("Storage","c786cd4a2f43acd47a2bcbd0182795ac","Item_Basket_01"),
            new LodgeAsset("Kitchen","f2e4b2e86f6231a44b17ce140d14b9df","Housing_Visual_KitchenRack_01"),
            new LodgeAsset("Kitchen","9d99f753d68b6c24bb919baa81479a3d","Housing_Visual_KitchenRack_03"),
            new LodgeAsset("Kitchen","7baeace4dc9681a4a8ca783503f026dc","Prop_Deco_Pitcher_01"),
            new LodgeAsset("Kitchen","46e38f4fcee96ab4486bb17a99d8c616","Prefab_Prop_Plate_01"),
            new LodgeAsset("Kitchen","d18dfd1dc4f3b32459bed9522e23dfce","Prop_Alch_Bottle_VSmall_01"),
            new LodgeAsset("Clutter","62f2c5eb6f1e9d64aa39e4c8a221e667","Item_Read_Book_01"),
            new LodgeAsset("Clutter","a710fe66a3b7f5c4e98bb3676d7dbca8","Prop_Item_Scroll_Map"),
            new LodgeAsset("Clutter","9e3d4e776036c424f858ab5af0543b73","Housing_Visual_WallDecoSet_03"),
            new LodgeAsset("Storage","9d259e35352d2984b89bea8dd754cadc","Mesh_Prop_Barrel_01","2c2ee4094d91c584f8b2c48d72bdcecd","Mat_Prop_Barrel_01"),
            new LodgeAsset("Furniture","0bddf7c5d3d6fe442add92c759b1bccb","Mesh_Prop_SmallTable_02","0c9921881fb382d489e9541bd19a5b20","Mat_Prop_Table_01"),
            new LodgeAsset("Lights","8d5b8bb475203bd44a6a0867b3174b9f","Mesh_Candle_Small_01","bf07a589662387f4ca9a7b61ce223183","Mat_Prop_Candles_01"),
            new LodgeAsset("Lights","4df06f98aa202244cad7bf17cc72a94a","Mesh_Prop_Candlestick_01","92160b83cd2b1ed4f80fe0290a68c2c3","Mat_Prop_Candlestick_01"),
            new LodgeAsset("Clutter","48a86e688bac2334da605209c11cfb9f","Mesh_Prop_Antler_Fragment","ec82d48088441574a89449a2c988fb9a","Mat_Prop_Antler_Fragment"),
            new LodgeAsset("Clutter","056df46493389114e99eaabe3c2d4187","Mesh_Item_Sketchbook_01","ba1ccb20e674929419779d57e985263d","Mat_Item_Sketchbook_01"),
        };
        internal static bool Listed(string guid) {
            foreach(var item in Catalog) if(item.guid==guid) return true;
            return false;
        }
    }
}
