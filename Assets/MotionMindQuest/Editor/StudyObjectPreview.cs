using System;
using System.Linq;
using MotionMind.Study;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    public sealed class StudyObjectPreview : EditorWindow
    {
        static readonly string[] BlockLabels = { "ED", "UD", "XD", "ED-LLM", "UD-LLM", "XD-LLM" };
        static readonly GestureSource[] Sources = { GestureSource.ED, GestureSource.UD, GestureSource.XD };
        static readonly string[] PhaseLabels = { "Training", "Test" };
        static readonly string[] CueLabels = Enumerable.Range(1, StudyReferents.Prompts.Length)
            .Select(id => id + ". " + StudyReferents.DisplayPrompt(id)).ToArray();

        PreviewRenderUtility preview;
        GameObject cube, sphere;
        AnimationClip cubeMotion, sphereMotion;
        Pose cubeRest, sphereRest;
        Vector3 cubeScale, sphereScale;
        int block, phase, cue;
        float time, duration;
        double startedAt;
        bool playing, showMotion;
        string error;

        [MenuItem("Tools/MotionMind/Preview Study Object Movements")]
        public static void Open() => GetWindow<StudyObjectPreview>("Study Object Preview");

        void OnDisable() => ReleasePreview();

        void ReleasePreview()
        {
            preview?.Cleanup();
            preview = null;
        }

        void OnGUI()
        {
            if (preview == null && error == null) {
                try { InitializePreview(); }
                catch (Exception exception) {
                    ReleasePreview();
                    error = exception.Message;
                }
            }
            if (error != null) {
                EditorGUILayout.HelpBox(error, MessageType.Error);
                return;
            }

            EditorGUI.BeginChangeCheck();
            block = EditorGUILayout.Popup("Block", block, BlockLabels);
            phase = EditorGUILayout.Popup("Phase", phase, PhaseLabels);
            cue = EditorGUILayout.Popup("Cue", cue, CueLabels);
            if (EditorGUI.EndChangeCheck()) SelectMovement();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Play movement")) {
                startedAt = EditorApplication.timeSinceStartup;
                playing = showMotion = true;
                time = 0;
            }
            if (GUILayout.Button("Reset")) ResetPlayback();
            EditorGUILayout.EndHorizontal();

            EditorGUI.BeginChangeCheck();
            time = EditorGUILayout.Slider("Time (seconds)", time, 0, duration);
            if (EditorGUI.EndChangeCheck()) {
                playing = false;
                showMotion = true;
            }

            Rect area = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint && area.width > 1 && area.height > 1) {
                SampleObjects();
                preview.camera.orthographicSize = Mathf.Max(3.1f, 7f * area.height / area.width);
                preview.BeginPreview(area, GUIStyle.none);
                preview.Render();
                GUI.DrawTexture(area, preview.EndPreview(), ScaleMode.StretchToFill, false);
            }
        }

        void Update()
        {
            if (!playing) return;
            time = Mathf.Min(duration, (float)(EditorApplication.timeSinceStartup - startedAt));
            playing = time < duration;
            Repaint();
        }

        void InitializePreview()
        {
            minSize = new Vector2(400, 320);
            preview = new PreviewRenderUtility();
            preview.camera.orthographic = true;
            preview.camera.nearClipPlane = 0.1f;
            preview.camera.farClipPlane = 30f;
            preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.camera.backgroundColor = new Color(0.15f, 0.17f, 0.20f);
            preview.camera.transform.position = new Vector3(2, 4, -12);
            preview.camera.transform.LookAt(new Vector3(0, 0.25f, 0));
            preview.ambientColor = new Color(0.55f, 0.55f, 0.55f);
            preview.lights[0].transform.rotation = Quaternion.Euler(35, -35, 0);
            preview.lights[0].intensity = 1.3f;

            var scene = EditorSceneManager.OpenPreviewScene(MemorabilityStudySetup.ScenePath);
            try {
                var roots = scene.GetRootGameObjects();
                var study = roots.SelectMany(root => root.GetComponentsInChildren<MemorabilityStudyController>(true)).Single();
                var transforms = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true)).ToArray();
                cube = CopyMesh(study.cube.transform, study.cube.transform.parent, 1.2f, 1.5f);
                sphere = CopyMesh(study.sphere.transform, study.sphere.transform.parent, -1.2f, 1.4f);
                var cylinder = transforms.Single(item => item.name == "Cylinder");
                var capsule = transforms.Single(item => item.name == "CapsuleParent");
                CopyMesh(cylinder.GetComponentInChildren<MeshFilter>().transform, cylinder, -2.8f, 0.7f);
                CopyMesh(capsule.GetComponentInChildren<MeshFilter>().transform, capsule, 2.8f, 1.1f);
                cubeRest = new Pose(cube.transform.localPosition, cube.transform.localRotation);
                sphereRest = new Pose(sphere.transform.localPosition, sphere.transform.localRotation);
                cubeScale = cube.transform.localScale;
                sphereScale = sphere.transform.localScale;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            SelectMovement();
        }

        GameObject CopyMesh(Transform mesh, Transform stimulus, float x, float scale)
        {
            var anchor = EditorUtility.CreateGameObjectWithHideFlags(stimulus.name, HideFlags.HideAndDontSave);
            preview.AddSingleGO(anchor);
            anchor.transform.localPosition = Vector3.right * x;
            anchor.transform.localScale = Vector3.one * scale;
            var copy = EditorUtility.CreateGameObjectWithHideFlags(mesh.name, HideFlags.HideAndDontSave,
                typeof(MeshFilter), typeof(MeshRenderer));
            preview.AddSingleGO(copy);
            copy.transform.SetParent(anchor.transform, false);
            copy.transform.localPosition = stimulus.InverseTransformPoint(mesh.position);
            copy.transform.localRotation = Quaternion.Inverse(stimulus.rotation) * mesh.rotation;
            copy.transform.localScale = stimulus == mesh ? Vector3.one : mesh.localScale;
            copy.GetComponent<MeshFilter>().sharedMesh = mesh.GetComponent<MeshFilter>().sharedMesh;
            copy.GetComponent<MeshRenderer>().sharedMaterials = mesh.GetComponent<MeshRenderer>().sharedMaterials;
            return copy;
        }

        void SelectMovement()
        {
            int id = cue + 1;
            var source = Sources[block % Sources.Length];
            // ED and XD show their training object response during reinforcement.
            var studyPhase = phase == 1 ? StudyPhase.Recall : source == GestureSource.UD ? StudyPhase.Training : StudyPhase.Reinforcement;
            int cubeId = StudyReferents.CubeAnimationReferent(source, studyPhase, id, id);
            cubeMotion = LoadMotion(StudyReferents.CubeClipNames[cubeId - 1]);
            sphereMotion = id >= 18 ? LoadMotion(StudyReferents.SphereClipNames[id - 18]) : null;
            duration = Mathf.Max(cubeMotion.length, sphereMotion != null ? sphereMotion.length : 0);
            ResetPlayback();
        }

        static AnimationClip LoadMotion(string name) =>
            AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animation/" + name + ".anim");

        void ResetPlayback()
        {
            playing = showMotion = false;
            time = 0;
        }

        void SampleObjects()
        {
            int id = cue + 1;
            cube.transform.SetLocalPositionAndRotation(cubeRest.position, cubeRest.rotation);
            cube.transform.localScale = cubeScale;
            sphere.transform.SetLocalPositionAndRotation(sphereRest.position, sphereRest.rotation);
            sphere.transform.localScale = sphereScale;
            if (showMotion) {
                cubeMotion.SampleAnimation(cube, Mathf.Min(time, cubeMotion.length));
                if (sphereMotion != null) sphereMotion.SampleAnimation(sphere, Mathf.Min(time, sphereMotion.length));
            } else {
                if (id == 14) cubeMotion.SampleAnimation(cube, 0);
                if (id == 15 || id == 20) cube.transform.localScale = Vector3.zero;
                if (id == 20) sphere.transform.localScale = Vector3.zero;
            }
        }
    }
}
