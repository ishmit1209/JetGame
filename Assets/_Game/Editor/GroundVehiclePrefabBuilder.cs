using System.IO;
using UnityEditor;
using UnityEngine;

public static class GroundVehiclePrefabBuilder
{
    [MenuItem("Jet Combat/Build Ground Vehicle Prefabs")]
    public static void Build()
    {
        Directory.CreateDirectory("Assets/_Game/Prefabs/Enemies"); Directory.CreateDirectory("Assets/_Game/Data/Enemies");
        Make("Vehicle_JeepRadar", JetCombat.Enemies.GroundEnemyVehicleRole.Radar, 500f, "RadarJeep.prefab");
        Make("Vehicle_JeepGun", JetCombat.Enemies.GroundEnemyVehicleRole.Gun, 500f, "GunJeep.prefab");
        Make("Vehicle_Stryker", JetCombat.Enemies.GroundEnemyVehicleRole.Stryker, 1100f, "Stryker.prefab");
        AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
    }

    private static void Make(string model, JetCombat.Enemies.GroundEnemyVehicleRole role, float hp, string file)
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Models/Vehicles/" + model + ".fbx"); if (source == null) return;
        string dataPath = "Assets/_Game/Data/Enemies/Ground" + model + ".asset";
        var data = AssetDatabase.LoadAssetAtPath<JetCombat.Enemies.GroundEnemyVehicleData>(dataPath);
        if (data == null) { data = ScriptableObject.CreateInstance<JetCombat.Enemies.GroundEnemyVehicleData>(); AssetDatabase.CreateAsset(data, dataPath); }
        data.role = role; data.maxHealth = hp; data.detectionRange = 4000f; data.gunRange = 2500f; data.samRange = 6000f; data.missileCount = 4;
        string[] cannonGuids = AssetDatabase.FindAssets("t:CannonData"); if (cannonGuids.Length > 0) data.cannonData = AssetDatabase.LoadAssetAtPath<JetCombat.Weapons.CannonData>(AssetDatabase.GUIDToAssetPath(cannonGuids[0]));
        string[] missileGuids = AssetDatabase.FindAssets("t:MissileData"); for (int i = 0; i < missileGuids.Length; i++) { var m = AssetDatabase.LoadAssetAtPath<JetCombat.Weapons.MissileData>(AssetDatabase.GUIDToAssetPath(missileGuids[i])); if (m.guidanceMode == JetCombat.Weapons.MissileGuidanceMode.Radar) data.radarMissile = m; else data.heatMissile = m; }
        EditorUtility.SetDirty(data);
        var root = (GameObject)PrefabUtility.InstantiatePrefab(source); root.name = model;
        var target = root.AddComponent<JetCombat.Weapons.GroundTarget>(); target.ConfigureTarget(true, 85f, 1.4f, hp);
        var vehicle = root.AddComponent<JetCombat.Enemies.GroundEnemyVehicle>(); var vs = new SerializedObject(vehicle); vs.FindProperty("data").objectReferenceValue = data; vs.FindProperty("groundTarget").objectReferenceValue = target; vs.ApplyModifiedPropertiesWithoutUndo();
        if (role == JetCombat.Enemies.GroundEnemyVehicleRole.Gun) { var cannon = root.AddComponent<JetCombat.Weapons.CannonController>(); var cs = new SerializedObject(cannon); cs.FindProperty("cannonData").objectReferenceValue = data.cannonData; var muzzle = Find(root.transform, "Muzzle"); if (muzzle != null) cs.FindProperty("muzzleTransform").objectReferenceValue = muzzle; cs.ApplyModifiedPropertiesWithoutUndo(); }
        PrefabUtility.SaveAsPrefabAssetAndConnect(root, "Assets/_Game/Prefabs/Enemies/" + file, InteractionMode.AutomatedAction); Object.DestroyImmediate(root);
    }
    private static Transform Find(Transform root, string n) { foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }
}
