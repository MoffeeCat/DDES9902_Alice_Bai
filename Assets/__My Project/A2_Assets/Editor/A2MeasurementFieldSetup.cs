using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

public static class A2MeasurementFieldSetup
{
    const string ScenePath = "Assets/__My Project/A2_Objects.unity";
    const string ButtonPath = "Assets/EZPZ Interaction Toolkit/Prefabs/_General Interactables/EZPZ Button Interactable.prefab";
    const string Group = "A2 Measurement Fields";

    public static void Batch()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Configure();
    }

    [MenuItem("Tools/How Big Is That/Set up A2 measurement fields")]
    public static void Configure()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != ScenePath || scene.isDirty)
            throw new InvalidOperationException("Open the saved A2_Objects scene outside Play Mode first.");
        var input = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ObjectsDimensionInput>(true)).Single();
        var so = new SerializedObject(input);
        var page = ((GameObject)so.FindProperty("dimensionsPage").objectReferenceValue).transform;
        var rig = (GameObject)so.FindProperty("keyboardRoot").objectReferenceValue;
        if (page.Find(Group)) { Debug.Log("A2 measurement fields already exist."); return; }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ButtonPath);
        var grey = AssetDatabase.LoadAssetAtPath<Material>("Assets/EZPZ Interaction Toolkit/Materials/Solid Grey - Light.mat");
        if (!prefab || !grey) throw new InvalidOperationException("EZPZ button or grey material missing.");
        var pose = page.Find("LargeBox_Button_Web");
        if (!pose) throw new InvalidOperationException("Dimensions page button orientation reference missing.");
        var previews = rig.GetComponentsInChildren<TextUtility>(true);
        if (previews.Length != 1) throw new InvalidOperationException("Expected one keyboard output.");
        var backupDir = Path.Combine(Path.GetTempPath(),"HowBigIsThat-A2-backups");
        Directory.CreateDirectory(backupDir);
        var backup = Path.Combine(backupDir,"A2_Objects-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".unity");
        File.Copy(ScenePath, backup);
        Undo.IncrementCurrentGroup();
        int undo = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Set up A2 measurement fields");
        try
        {
            ConnectKeys(rig, input);
            var group = Child(Group, page);
            string[] names = { "Width or Diameter", "Depth", "Height", "Confirm Dimensions" };
            string[] values = { "widthOrDiameterValue", "depthValue", "heightValue", "confirmCaption" };
            string[] highlights = { "widthHighlight", "depthHighlight", "heightHighlight" };
            UnityAction[] actions = {input.SelectWidthOrDiameter,input.SelectDepth,input.SelectHeight,input.Confirm};
            for (int i = 0; i < names.Length; i++)
            {
                bool confirm = i == 3;
                var row = Child(names[i], group);
                // Page-local coordinates within the existing panel; +X faces the player.
                row.localPosition = new Vector3(.065f, confirm ? -.018f : .25f, confirm ? -.627f : -1.23f + .60f*i);
                row.localRotation = pose.localRotation;
                var button = (GameObject)PrefabUtility.InstantiatePrefab(prefab,row);
                Undo.RegisterCreatedObjectUndo(button,"Add field button");
                button.transform.localPosition = Vector3.zero;
                button.transform.localRotation = Quaternion.identity;
                button.transform.localScale = new Vector3(confirm ? .84f : .43f,.39f,.29f);
                var graphics = button.transform.Find("Graphics").GetComponent<MeshRenderer>();
                graphics.sharedMaterial = grey;
                var field = button.GetComponentInChildren<TMP_Text>(true);
                field.text = confirm ? "Confirm Dimensions (unavailable)" : "----";
                field.fontSize = confirm ? .09f : .17f;
                field.alignment = TextAlignmentOptions.Center;
                var click = button.GetComponent<InteractableGeneral>();
                UnityEventTools.AddPersistentListener(click.onPrimaryInteract, actions[i]);
                foreach (var obj in new UnityEngine.Object[]{button.transform, graphics,field,click}) Record(obj);
                so.FindProperty(values[i]).objectReferenceValue = field;
                if (confirm) continue;
                var title = ExtraLabel(field,"Field Title", i==0 ? "Width (cm)" : names[i]+" (cm)",.51f,.13f);
                if(i==0) so.FindProperty("widthOrDiameterTitle").objectReferenceValue = title;
                if(i==1) so.FindProperty("depthFieldRoot").objectReferenceValue = row.gameObject;
                var mark = ExtraLabel(field,"Active underline","____",-.105f,.11f);
                mark.color = new Color(.08f,.27f,.38f);
                mark.gameObject.SetActive(false);
                so.FindProperty(highlights[i]).objectReferenceValue = mark.gameObject;
            }
            so.FindProperty("keyboardPreview").objectReferenceValue = null;
            so.ApplyModifiedProperties();
            foreach(var go in new[]{previews[0].gameObject, rig})
            {
                Undo.RecordObject(go,"Hide keyboard output or rig");
                go.SetActive(false);
                Record(go);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            if(!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save A2_Objects.");
            Undo.CollapseUndoOperations(undo);
            Debug.Log("A2_FIELDS_SAVED. Backup: " + backup);
        }
        catch
        {
            Undo.RevertAllDownToGroup(undo);
            throw;
        }
    }

    static void ConnectKeys(GameObject rig, ObjectsDimensionInput input)
    {
        var seen = new HashSet<string>();
        foreach(var key in rig.GetComponentsInChildren<InteractableGeneral>(true))
        {
            bool enabledKey = true;
            for(var t = key.transform; t != rig.transform; t = t.parent)
                enabledKey &= t.gameObject.activeSelf;
            if(!enabledKey) continue;
            var e = key.onPrimaryInteract;
            var calls = new SerializedObject(key).FindProperty("onPrimaryInteract.m_PersistentCalls.m_Calls");
            for(int i=0;i<e.GetPersistentEventCount();i++)
            {
                if(!(e.GetPersistentTarget(i) is TextUtility)) continue;
                string method = e.GetPersistentMethodName(i);
                string arg = calls.GetArrayElementAtIndex(i).FindPropertyRelative("m_Arguments.m_StringArgument").stringValue;
                Undo.RecordObject(key,"Connect A2 key");
                if(method=="Backspace") { arg="Backspace"; UnityEventTools.RegisterVoidPersistentListener(e,i,input.Backspace); }
                else if(method=="Append" && arg.Length==1 && arg[0]>='0' && arg[0]<='9')
                    UnityEventTools.RegisterStringPersistentListener(e,i,input.AppendDigit,arg);
                else throw new InvalidOperationException("Unexpected active keyboard key: "+key.name+" / "+arg);
                if(!seen.Add(arg)) throw new InvalidOperationException("Duplicate active key: "+arg);
                Record(key);
            }
        }
        if(seen.Count!=11) throw new InvalidOperationException("Expected 10 digits and Backspace. Found: "+string.Join(", ",seen));
    }

    static Transform Child(string name,Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent,false);
        Undo.RegisterCreatedObjectUndo(go,"Create A2 measurement controls");
        return go.transform;
    }

    static TMP_Text ExtraLabel(TMP_Text original,string name,string text,float y,float size)
    {
        var label = UnityEngine.Object.Instantiate(original,original.transform.parent);
        Undo.RegisterCreatedObjectUndo(label.gameObject,"Add A2 label");
        label.name=name;
        label.rectTransform.anchoredPosition += Vector2.up*y;
        label.text=text;
        label.fontSize=size;
        label.raycastTarget=false;
        return label;
    }

    static void Record(UnityEngine.Object obj)
    {
        if(PrefabUtility.IsPartOfPrefabInstance(obj)) PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
        EditorUtility.SetDirty(obj);
    }
}
