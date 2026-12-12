using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Game.Unity.Editor
{
    internal static class PlatformerCharacterBuilder
    {
        private const string Art = "Assets/Game/Unity/UnityChanArt/";
        private const string Model = "Assets/UnityChan/Models/unitychan.fbx";

        public static PlatformerCharacter Place(Transform parent)
        {
            var visual = new GameObject("Character").AddComponent<PlatformerCharacter>();
            visual.transform.SetParent(parent, false);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(Model));
            model.name = "Unity-chan";
            model.transform.SetParent(visual.transform, false);
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(material =>
                    AssetDatabase.LoadAssetAtPath<Material>(Art + material.name + ".mat")
                    ?? throw new InvalidOperationException($"素材がありません: {material.name}")).ToArray();
            }

            var animator = model.GetComponent<Animator>();
            animator.runtimeAnimatorController = Controller();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            visual.Configure(animator);
            return visual;
        }

        private static AnimatorController Controller()
        {
            var path = Art + "WindTerraceRunner.controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller != null)
            {
                return controller;
            }

            controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            var machine = controller.layers[0].stateMachine;
            foreach (var (name, file) in new[] { ("Idle", "WAIT00"), ("Run", "RUN00_F"), ("Jump", "JUMP00") })
            {
                var motion = AssetDatabase.LoadAllAssetsAtPath($"Assets/UnityChan/Animations/unitychan_{file}.fbx")
                    .OfType<AnimationClip>().Single(clip => clip.name == file);
                machine.AddState(name).motion = motion;
            }

            return controller;
        }
    }
}
