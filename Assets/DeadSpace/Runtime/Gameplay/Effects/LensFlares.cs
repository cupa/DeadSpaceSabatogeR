using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// Lens flares (GameWorld::createVisualNodeLensFlare, registerNodeDirectionFlare / SideFlare, renderLensFlares).
    /// The level's flare nodes are taken out of the scene and drawn instead as additive sprites over the view
    /// (texturepacks_ui/fx_lensflare*), sized against the 320-pixel-high screen the game was made for:
    /// <list type="bullet">
    /// <item>"lens_flare..." glows (fx_lensflare/lens_flare_01) within 6 m (Tweaks 0x3c0, squared) that the camera can
    /// see: they fade in and out over 200 ms (0x3d4) as they come into and out of sight, show only while looked at
    /// almost straight on (0.925, 0x3d0), and shrink from full size at 4 m (0x3c4) to half (0x3c8, 0x3cc) at 6 m (0x3bc).</item>
    /// <item>"lens_flare_sun" / "lens_flare_boss": the sun or reactor flare (its _01 sprite) with its ghosts (_02, _03,
    /// _04) strung along the line through the middle of the screen, while within 60 degrees of the view.</item>
    /// <item>"dir_flare...": a light pointing along its node's axis (fx_lensflare_tall/lens_flare_02), seen when it
    /// faces the camera within 12 m (0x3e0), full to 7 m (0x3d8) and gone by 12 m (0x3dc).</item>
    /// <item>"side_flare..." (the tram tunnel's lights): a full-height glow at the left or right edge of the screen as
    /// one passes within 6 m (0x3e8), full inside 2 m (0x3e4), strongest when the light is side-on.</item>
    /// </list>
    /// </summary>
    public sealed class LensFlares : MonoBehaviour
    {
        private const float ReferenceHeight = 320f;
        private const float FadeSeconds = 0.2f;
        private const float GlowRange = 6f, GlowFullRange = 4f, GlowFacing = 0.925f, GlowMinScale = 0.5f;
        private const float SunFacing = 0.5f;
        private const float DirRange = 12f, DirFullRange = 7f;
        private const float SideRange = 6f, SideFullRange = 2f;

        private const string GlowSprite = "fx_lensflare/lens_flare_01.tif";
        private const string DirSprite = "fx_lensflare_tall/lens_flare_02.tif";
        private const string SideSprite = "fx_lensflare/lens_flare_side_01.tif";

        private enum Kind { Glow, Sun, Boss, Direction, Side }

        private readonly List<Flare> _flares = new();
        private Func<string, Sprite> _sprites;
        private Material _material;
        private int _occluders;

        public int Count => _flares.Count;

        public static bool IsFlareNode(string name) => KindOf(name) != null;

        private static Kind? KindOf(string name)
        {
            if (name.StartsWith("lens_flare_sun", StringComparison.Ordinal)) return Kind.Sun;
            if (name.StartsWith("lens_flare_boss", StringComparison.Ordinal)) return Kind.Boss;
            if (name.StartsWith("lens_flare", StringComparison.Ordinal)) return Kind.Glow;
            if (name.StartsWith("dir_flare", StringComparison.Ordinal)) return Kind.Direction;
            if (name.StartsWith("side_flare", StringComparison.Ordinal)) return Kind.Side;
            return null;
        }

        /// <param name="sprites">The UI sprite atlas lookup.</param>
        /// <param name="unlit">The game's unlit shader (drawn additively here).</param>
        /// <param name="occluders">What hides a flare from the camera (the level's solid geometry).</param>
        public void Initialize(Transform root, Func<string, Sprite> sprites, Shader unlit, int occluders)
        {
            _sprites = sprites;
            _occluders = occluders;
            foreach (var node in root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                var kind = KindOf(node.name);
                if (kind == null || InProp(node)) continue;
                // Model::orphanNode: the flare's own mesh is never drawn.
                foreach (var r in node.GetComponentsInChildren<Renderer>(includeInactive: true)) r.enabled = false;
                _flares.Add(new Flare { Node = node, Kind = kind.Value });
            }
            if (_flares.Count == 0) return;
            if (unlit == null) return;
            _material = new Material(unlit) { name = "lens_flares" };
            _material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _material.SetFloat("_DstBlend", (float)BlendMode.One);
            _material.SetFloat("_ZWrite", 0f);
            _material.SetFloat("_ZTest", (float)CompareFunction.Always);
            _material.SetFloat("_Cull", (float)CullMode.Off);
            RenderPipelineManager.endCameraRendering += Draw;
        }

        /// <summary>Props animate their own flares (the store's, ShopTerminal); only the level's are drawn here.</summary>
        private static bool InProp(Transform node)
        {
            for (var t = node; t != null; t = t.parent)
                if (t.GetComponent<World.ActorDefinition>() is { } actor && actor.Prefab != null
                    && actor.Prefab.IndexOf("/intobj_", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= Draw;
            if (_material != null) Destroy(_material);
        }

        /// <summary>Sight and the 200 ms fades (updateVisuals), once a frame.</summary>
        private void Update()
        {
            var view = UnityEngine.Camera.main;
            if (view == null) return;
            var eye = view.transform.position;
            var forward = view.transform.forward;
            foreach (var flare in _flares)
            {
                if (flare.Kind is Kind.Direction or Kind.Side || flare.Node == null) continue;
                var toFlare = flare.Node.position - eye;
                var distance = toFlare.magnitude;
                var facing = distance > 1e-4f ? Vector3.Dot(forward, toFlare / distance) : 0f;
                var seen = flare.Kind == Kind.Glow
                    ? distance <= GlowRange && OnScreen(view, flare.Node.position) && Clear(eye, flare.Node.position)
                    : facing > SunFacing && Clear(eye, flare.Node.position);
                flare.Fade = Mathf.MoveTowards(flare.Fade, seen ? 1f : 0f, Time.deltaTime / FadeSeconds);
            }
        }

        private static bool OnScreen(UnityEngine.Camera view, Vector3 point)
        {
            var p = view.WorldToViewportPoint(point);
            return p.z > 0f && p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f;
        }

        /// <summary>GameWorld::isPointVisible: nothing solid between the camera and the flare.</summary>
        private bool Clear(Vector3 eye, Vector3 point)
        {
            var d = point - eye;
            var length = d.magnitude;
            return length < 0.05f || !Physics.Raycast(eye, d / length, length - 0.05f, _occluders, QueryTriggerInteraction.Ignore);
        }

        private void Draw(ScriptableRenderContext context, UnityEngine.Camera view)
        {
            if (view != UnityEngine.Camera.main || _material == null || _sprites == null) return;
            var scale = view.pixelHeight / ReferenceHeight;
            var eye = view.transform.position;
            var forward = view.transform.forward;
            var right = view.transform.right;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, view.pixelWidth, 0f, view.pixelHeight);
            foreach (var flare in _flares)
            {
                if (flare.Node == null) continue;
                var toFlare = flare.Node.position - eye;
                var distance = toFlare.magnitude;
                if (distance < 1e-4f) continue;
                var facing = Vector3.Dot(forward, toFlare / distance);
                var screen = view.WorldToScreenPoint(flare.Node.position);
                switch (flare.Kind)
                {
                    case Kind.Glow:
                    {
                        if (flare.Fade <= 0f || facing <= GlowFacing || screen.z <= 0f) break;
                        var near = distance <= GlowFullRange ? 1f : Mathf.Clamp01((GlowRange - distance) / (GlowRange - GlowFullRange));
                        var alpha = (facing - GlowFacing) / (1f - GlowFacing) * near * flare.Fade;
                        DrawCentred(GlowSprite, screen, scale * (GlowMinScale + (1f - GlowMinScale) * near), alpha);
                        break;
                    }
                    case Kind.Sun:
                    case Kind.Boss:
                    {
                        if (flare.Fade <= 0f || screen.z <= 0f) break;
                        var set = flare.Kind == Kind.Sun ? "sun" : "boss";
                        var centre = new Vector2(view.pixelWidth * 0.5f, view.pixelHeight * 0.5f);
                        var at = (Vector2)screen;
                        DrawCentred($"fx_lensflare_{set}/lens_flare_{set}_01.tif", at, scale, flare.Fade);
                        // The ghosts lie on the line from the flare through the middle of the screen.
                        DrawCentred($"fx_lensflare_{set}_ingame/lens_flare_{set}_02.tif", Vector2.LerpUnclamped(at, centre, 1.1f), scale, flare.Fade);
                        DrawCentred($"fx_lensflare_{set}_ingame/lens_flare_{set}_03.tif", Vector2.LerpUnclamped(at, centre, 1.3f), scale, flare.Fade);
                        DrawCentred($"fx_lensflare_{set}/lens_flare_{set}_04.tif", centre, scale, flare.Fade);
                        DrawCentred($"fx_lensflare_{set}_ingame/lens_flare_{set}_02.tif", Vector2.LerpUnclamped(at, centre, 1.75f), scale, flare.Fade);
                        break;
                    }
                    case Kind.Direction:
                    {
                        if (distance > DirRange || screen.z <= 0f || !OnScreen(view, flare.Node.position)) break;
                        // Seen only from in front of the light.
                        var toward = -Vector3.Dot(flare.Node.forward, toFlare / distance);
                        if (toward <= 0f || !Clear(eye, flare.Node.position)) break;
                        var near = distance <= DirFullRange ? 1f : (DirRange - distance) / (DirRange - DirFullRange);
                        DrawCentred(DirSprite, screen, scale, toward * near);
                        break;
                    }
                    case Kind.Side:
                    {
                        if (distance > SideRange) break;
                        var near = distance <= SideFullRange ? 1f : 1f - (distance - SideFullRange) / (SideRange - SideFullRange);
                        var along = Vector3.Dot(forward, flare.Node.forward);
                        var alpha = (along > 0f ? 1f - along : along + 1f) * near;
                        var sprite = _sprites(SideSprite);
                        if (sprite == null || alpha <= 0f) break;
                        var width = DeadSpace.Import.UiSpriteLibrary.SizeOf(sprite).x * scale;
                        var left = Vector3.Dot(right, toFlare) < 0f;
                        DrawRect(sprite, new Rect(left ? 0f : view.pixelWidth - width, 0f, width, view.pixelHeight), alpha);
                        break;
                    }
                }
            }
            GL.PopMatrix();
        }

        private void DrawCentred(string name, Vector2 at, float scale, float alpha)
        {
            var sprite = _sprites(name);
            if (sprite == null || alpha <= 0f) return;
            var size = DeadSpace.Import.UiSpriteLibrary.SizeOf(sprite) * scale;
            DrawRect(sprite, new Rect(at - size * 0.5f, size), alpha);
        }

        private void DrawRect(Sprite sprite, Rect rect, float alpha)
        {
            var texture = sprite.texture;
            var uv = sprite.textureRect;
            var u0 = uv.xMin / texture.width;
            var u1 = uv.xMax / texture.width;
            var v0 = uv.yMin / texture.height;
            var v1 = uv.yMax / texture.height;
            _material.SetTexture("_BaseMap", texture);
            _material.SetPass(0);
            GL.Begin(GL.QUADS);
            GL.Color(new Color(1f, 1f, 1f, Mathf.Clamp01(alpha)));
            GL.TexCoord2(u0, v0); GL.Vertex3(rect.xMin, rect.yMin, 0f);
            GL.TexCoord2(u0, v1); GL.Vertex3(rect.xMin, rect.yMax, 0f);
            GL.TexCoord2(u1, v1); GL.Vertex3(rect.xMax, rect.yMax, 0f);
            GL.TexCoord2(u1, v0); GL.Vertex3(rect.xMax, rect.yMin, 0f);
            GL.End();
        }

        private sealed class Flare
        {
            public Transform Node;
            public Kind Kind;
            public float Fade;
        }
    }
}
