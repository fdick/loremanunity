using System;
using System.Collections.Generic;
using Loreman.Npc;
using UnityEditor;
using UnityEngine;

namespace Loreman.Dialogues.Editor
{
    /// <summary>Finds, among the layouts the project has (<see cref="NpcLayoutAsset"/>, one for each Loreman project), the places to draw a program by. The assets are looked up once until something is imported.</summary>
    internal static class NpcLayoutLocator
    {
        private static List<NpcLayoutAsset> _assets;

        /// <summary>The places of the states by their keys, or null: no build of the project drew this brain (it is written in code, or the build is older than the layout).</summary>
        public static IReadOnlyDictionary<long, Vector2> Find(NpcInstance instance) => instance == null ? null : Find(instance.NpcId, instance.Program);

        public static IReadOnlyDictionary<long, Vector2> Find(Guid npcId, BrainProgram program)
        {
            IReadOnlyDictionary<long, Vector2> best = null;
            var most = 0;
            foreach (var asset in Assets())
            {
                if (asset == null || asset.Layout == null) continue;
                var places = asset.Layout.For(npcId, program, out var found);
                if (places == null || found <= most) continue;
                best = places;
                most = found;
            }
            return best;
        }

        public static void Invalidate() => _assets = null;

        private static List<NpcLayoutAsset> Assets()
        {
            if (_assets != null) return _assets;
            _assets = new List<NpcLayoutAsset>();
            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(NpcLayoutAsset)))
            {
                var asset = AssetDatabase.LoadAssetAtPath<NpcLayoutAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset != null) _assets.Add(asset);
            }
            return _assets;
        }

        private sealed class Watch : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom) => Invalidate();
        }
    }
}
