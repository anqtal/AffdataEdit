using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Affdata.Core.Chart;
using Arcade.Gameplay.Chart;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arcade.Gameplay
{
    // Managers retain editor state and visibility decisions. Only visible geometry reaches these buffers.
    [DefaultExecutionOrder(32000)]
    public sealed partial class ArcNoteRenderer : MonoBehaviour
    {
        internal static ArcNoteRenderer Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => Instance = null;
        // AffdataPlay's Arc shader applies this after the skin and note alpha.
        internal const float ArcOpacityMultiplier = ArcadeAlphaAppearance.ArcOpacity;
        [StructLayout(LayoutKind.Sequential)]
        internal struct NoteInstance
        {
            public Matrix4x4 Transform;
            public Vector4 HighColor, LowColor, UvTransform, ClipHeight, Options, Slide, Overlap;
            public static NoteInstance Create(Matrix4x4 transform, int mode, bool selected = false) => new NoteInstance
            {
                Transform = transform, HighColor = Color.white, LowColor = Color.white,
                UvTransform = new Vector4(1,1,0,0), ClipHeight = new Vector4(0,1,0,0),
                Options = new Vector4(mode,1,0,selected ? 1 : 0)
            };
        }
        private struct Item
        {
            public ArcNote Note;
            public bool ResidentTap;
            public Mesh Mesh;
            public Texture Texture;
            public int Submesh, Layer, LayerValue, Order, Queue, DepthTest, DepthWrite;
            public bool SameDraw(Item other) => ResidentTap == other.ResidentTap && ReferenceEquals(Mesh, other.Mesh) && ReferenceEquals(Texture, other.Texture) && Submesh == other.Submesh
                && Layer == other.Layer && Queue == other.Queue
                && DepthTest == other.DepthTest && DepthWrite == other.DepthWrite;
        }
        private sealed class Draw
        {
            public Item Item;
            public Material Material;
            public bool Selected;
            public readonly MaterialPropertyBlock Properties = new MaterialPropertyBlock();
            public MaterialPropertyBlock SelectionProperties;
            public void Reset()
            {
                Item = default; Material = null; Selected = false;
                Properties.Clear(); SelectionProperties?.Clear();
            }
        }
        private readonly List<Item> items = new List<Item>();
        private readonly List<GraphicsBuffer.IndirectDrawIndexedArgs> commands = new List<GraphicsBuffer.IndirectDrawIndexedArgs>();
        private readonly List<Draw> draws = new List<Draw>();
        private readonly Dictionary<(int,int,int,bool), Material> materials = new Dictionary<(int,int,int,bool), Material>();
        private readonly Plane[] frustum = new Plane[6];
        private readonly Dictionary<Mesh, Bounds> meshBounds = new Dictionary<Mesh, Bounds>();
        private readonly Dictionary<string, (int id, int value)> sortingLayers = new Dictionary<string, (int, int)>();
        private Vector3 cameraPosition, cameraForward;
        private bool orthographic, viewOnBack;
        private GraphicsBuffer instanceBuffer, commandBuffer;
        private Camera cameraForFrame;
        private Texture whiteTexture;
        private Mesh connectionMesh;
        private Matrix4x4 undoTapSkin;
        private Color connectionColor;
        private readonly Dictionary<ArcArcTap, Vector2> connectionPositions = new Dictionary<ArcArcTap, Vector2>();
        private int frame = -1;
        private int activeDraws;
        public int VisibleInstanceCount => visibleItemCount;
        public int DrawCount => commands.Count;
        private static readonly int NotesId = Shader.PropertyToID("_Notes"), OffsetId = Shader.PropertyToID("_NoteOffset"),
            SelectionId = Shader.PropertyToID("_NoteSelection"), TextureId = Shader.PropertyToID("_MainTex");

        private void Awake() { Instance = this; }
        private void LateUpdate()
        {

            frame = Time.frameCount;
            items.Clear(); commands.Clear(); visibleItemCount = 0; skyLineDraw = skyLabelDraw = -1;
            meshBounds.Clear(); sortingLayers.Clear();
            if (pickingChart != ArcGameplayManager.Instance.Chart)
            {
                pickingMeshes.Clear();
                pickingChart = ArcGameplayManager.Instance.Chart;
            }
            cameraForFrame = ArcCameraManager.Instance ? ArcCameraManager.Instance.GameplayCamera : null;
            if (!cameraForFrame || !ArcGameplayManager.Instance.IsLoaded) { TrimInactiveDraws(0); return; }
            GeometryUtility.CalculateFrustumPlanes(cameraForFrame, frustum);
            cameraPosition = cameraForFrame.transform.position;
            cameraForward = cameraForFrame.transform.forward;
            orthographic = cameraForFrame.orthographic;
            float cameraYaw = cameraForFrame.transform.eulerAngles.y;
            viewOnBack = cameraYaw < 90f || cameraYaw > 270f;
            whiteTexture = Texture2D.whiteTexture;
            connectionMesh = ArcNoteMeshes.Connection;
            undoTapSkin = Matrix4x4.Scale(new Vector3(-1f / ArcTapNoteManager.Instance.WidthScale, 1, 1));
            connectionColor = ArcArcManager.Instance.ConnectionColor;
            connectionPositions.Clear();
            PrepareStyles();
            FlushTapChanges();
            ArcTimingManager.Instance.SubmitBeatlines(this, cameraForFrame);
            Arcade.Compose.AdeGridManager.Instance?.SubmitGrid(this, cameraForFrame);
            foreach (var hold in ArcHoldNoteManager.Instance.RenderingHolds)
                if (hold.Enable) SubmitGroundNote(hold.RenderMatrix,
                    hold.Highlight ? ArcHoldNoteManager.Instance.HighlightSprite : ArcHoldNoteManager.Instance.DefaultSprite,
                    hold.Selected, hold.Alpha, hold.From, hold.To, 1, ArcHoldNoteManager.Instance.HoldNoteMatrial.renderQueue, hold);
            var taps = ArcTapNoteManager.Instance;
            var sprite = taps.DefaultSprite;
            if (sprite)
            {
                Mesh mesh = ArcNoteMeshes.Sprite(sprite);
                Texture texture = sprite.texture;
                int queue = taps.ShaderdMaterial.renderQueue;
                int layer = SortingLayer.NameToID("Note"), layerValue = SortingLayer.GetLayerValueFromID(layer);
                var template = new Item { Mesh = mesh, Texture = texture, Layer = layer, LayerValue = layerValue, Order = 1, Queue = queue, DepthTest = (int)CompareFunction.Always };
                var input = new FrameInput { Data = NoteInstance.Create(Matrix4x4.identity, 0), LocalBounds = mesh.bounds };
                var key = new SortKey { LayerValue = layerValue, Order = template.Order, Queue = queue, ArcGroup = ArcSortGroup.Flat };
                foreach (var tap in taps.RenderingTaps)
                {
                    if (tap.GpuPresentationFrame == Time.frameCount)
                        QueueResidentTap(tap, template, input, key);
                    else
                    {
                        Sprite noteSprite = taps.GetSprite(tap);
                        SubmitGroundNote(taps.GetRenderMatrix(tap), ArcNoteMeshes.Sprite(noteSprite), noteSprite.texture,
                            tap.Selected, tap.Alpha, 0, 1, 0, queue, tap);
                    }
                    SubmitConnections(tap);
                }
            }
            foreach (var arc in ArcArcManager.Instance.RenderingArcs)
                if (arc.Enable && arc.arcRenderer != null) arc.arcRenderer.Submit(this);
            foreach (var tap in ArcArcManager.Instance.RenderingArcTaps) SubmitArcTap(tap);
            foreach (var slide in ArcSlideManager.Instance.RenderingSlides)
                slide.Visual?.Submit(this);
            Upload();
        }

        private void SubmitArcTap(ArcArcTap tap)
        {
            if (!tap.Enable) return;
            var manager = ArcArcManager.Instance;
            Matrix4x4 parent = arcLayerMatrix;
            Mesh mesh = tap.Arc.IsSfx ? ArcNoteMeshes.Sfx : ArcNoteMeshes.Cube;
            var data = NoteInstance.Create(parent * tap.ModelMatrix, 3, tap.Selected);
            data.HighColor = tap.TintColor;
            data.Options.y = tap.Alpha;
            float opacity = data.HighColor.w * data.Options.y;
            for (int submesh = 0, count = tap.Arc.IsSfx ? sfxTapSubmeshes : normalTapSubmeshes; submesh < count; submesh++)
            {
                Material material = tap.Arc.IsSfx ? (submesh == 0 ? manager.SfxArcTapNoteMaterial : manager.SfxArcTapCoreMaterial) : manager.ArcTapMaterial;
                var style = GetStyle(material);
                data.UvTransform = style.Uv;
                int order = style.TransparentMesh || opacity < 1f ? TransparentArcTapOrder : OpaqueArcTapOrder;
                Submit(mesh, style.Texture, data, "ArcTap", order, style.Queue, submesh, depthWrite: 1, note: tap);
            }
            var shadow = tap.Arc.IsSfx ? sfxTapShadow : normalTapShadow;
            if (manager.ArcTapShadowSkin)
            {
                Color color = tap.ShadowColor;
                if (color.a <= 0) return;
                var style = GetStyle(shadow);
                var sprite = GetSprite(manager.ArcTapShadowSkin);
                Matrix4x4 local = tap.GetShadowMatrix(sprite.Bounds, style.Rotation);
                var shadowData = NoteInstance.Create(parent * local * style.Flip, 0);
                shadowData.HighColor = color;
                Submit(sprite.Mesh, sprite.Texture, shadowData, "Arc", 2, style.Queue, sortGroup: ArcSortGroup.TapShadow);
            }
        }

        private void SubmitConnections(ArcTap tap)
        {
            if (tap.ConnectedArcTaps.Count == 0 || tap.Width == 0) return;
            // Undo the skin's X flip and width scale, as the former connection prefab did.
            Matrix4x4 parent = ArcTapNoteManager.Instance.GetRenderMatrix(tap) * undoTapSkin
                * Matrix4x4.Scale(new Vector3(1 / tap.Width, 1, 1));
            if (tap.Position > 100000 || tap.Position < -100000) return;
            Vector3 start = parent.MultiplyPoint3x4(Vector3.zero);
            // Keep the quad in the transformed connection plane, including vertical lines.
            Vector3 normal = Vector3.Cross(parent.MultiplyVector(Vector3.right), parent.MultiplyVector(Vector3.forward));
            if (normal.sqrMagnitude <= 0.000000000001f) return;
            Color color = connectionColor;
            color.a = Mathf.Clamp01(tap.Alpha) * ConnectionLineStyle.Opacity
                * (1 - .333335f * ArcCameraManager.Instance.EnwidenRatio);
            foreach (var arcTap in tap.ConnectedArcTaps)
            {
                if (!connectionPositions.TryGetValue(arcTap, out Vector2 position))
                {
                    position = arcTap.GetConnectionCenter();
                    // End relative to the raised Tap. The ArcTap end stays in its original plane.
                    position.y -= .5f + ArcTapNoteManager.RenderHeight;
                    connectionPositions.Add(arcTap, position);
                }
                var data = NoteInstance.Create(parent, 0);
                data.HighColor = color;
                Submit(connectionMesh, null, data, "Arc", 3, sortGroup: ArcSortGroup.Connection,
                    connectionEnd: new Vector3(position.x - LanePosition.RenderWorldX(tap.Track, tap.FloatLane), 0, position.y), connectionNormal: normal);
            }
        }

        private static Matrix4x4 ConnectionTransform(Vector3 start, Vector3 direction, Vector3 normal, float length)
        {
            Vector3 forward = direction / length;
            Vector3 right = Vector3.Cross(normal, forward);
            if (right.sqrMagnitude <= .000000000001f)
                return Matrix4x4.TRS(start, Quaternion.LookRotation(direction, normal), new Vector3(1, 1, length));
            right.Normalize();
            Vector3 up = Vector3.Cross(forward, right);
            return new Matrix4x4(new Vector4(right.x, right.y, right.z, 0), new Vector4(up.x, up.y, up.z, 0),
                new Vector4(direction.x, direction.y, direction.z, 0), new Vector4(start.x, start.y, start.z, 1));
        }

        private void SubmitGroundNote(Matrix4x4 matrix, Sprite sprite, bool selected, float alpha,
            float from, float to, int mode, int queue, ArcNote note)
        {
            if (!sprite) return;
            SubmitGroundNote(matrix, ArcNoteMeshes.Sprite(sprite), sprite.texture, selected, alpha, from, to, mode, queue, note);
        }

        private void SubmitGroundNote(Matrix4x4 matrix, Mesh mesh, Texture texture, bool selected, float alpha,
            float from, float to, int mode, int queue, ArcNote note)
        {
            var data = NoteInstance.Create(matrix, mode, selected);
            data.Options.y = alpha;
            data.ClipHeight = new Vector4(from, to, 0, 0);
            Submit(mesh, texture, data, "Note", note is ArcTap ? 1 : 0, queue, sortGroup: ArcSortGroup.Flat, note: note);
        }

        // A sprite drawn from values; the renderer supplies only its sorting and material settings.
        internal void SubmitSprite(Sprite sprite, Matrix4x4 matrix, Color color, SpriteRenderer style, int order, int mode)
        {
            if (!sprite) return;
            var cached = GetStyle(style);
            var geometry = GetSprite(sprite);
            matrix *= cached.Flip;
            var data = NoteInstance.Create(matrix, mode);
            data.HighColor = color;
            Submit(geometry.Mesh, geometry.Texture, data, cached.Layer,
                order, cached.Queue);
        }

        internal int ArcTopOrder(float worldZ) => (int)((viewOnBack ? -worldZ : worldZ) * 200f) + 2;

        internal void SubmitHead(ArcArcVisual arc, Matrix4x4 parent, Texture texture)
        {
            if (!arc.EnableHead) return;
            bool trace = arc.Arc.IsVoid;
            // Match the segment cross section without changing the head width or depth.
            var scale = trace ? new Vector3(ArcArcRenderer.OffsetVoid, .14f, ArcArcRenderer.OffsetVoid)
                : new Vector3(ArcArcRenderer.OffsetNormal, ArcArcRenderer.OffsetNormal, ArcArcRenderer.OffsetNormal);
            var local = Matrix4x4.TRS(new Vector3(ArcAlgorithm.ArcXToWorld(arc.Arc.XStart), ArcAlgorithm.ArcYToWorld(arc.Arc.YStart),0),
                Quaternion.identity, scale);
            var data = NoteInstance.Create(parent * Matrix4x4.Translate(arc.HeadOffset) * local, 2, arc.Selected);
            data.HighColor = arc.HeadHighColor;
            data.LowColor = arc.HeadLowColor;
            data.ClipHeight.z = data.ClipHeight.w = arc.Arc.YStart;
            data.Options.y = trace ? 1 : ArcOpacityMultiplier * ArcOpacityMultiplier;
            Submit(ArcNoteMeshes.Head, texture, data, "ArcTap", ArcTopOrder(data.Transform.m23), note: arc.Arc);
        }

        internal void SubmitSlide(Mesh mesh, Matrix4x4 matrix, int mode, Color color, Vector4 slide, Vector4 overlap,
            Texture texture, string layer, int order, int queue, bool selected, ArcNote note = null, float alpha = 1)
        {
            if (mesh.vertexCount == 0) return;
            var data = NoteInstance.Create(matrix, mode, selected);
            data.HighColor = color;
            data.Options.y = alpha;
            data.Slide = slide;
            data.Overlap = overlap;
            Submit(mesh, texture, data, layer, order, queue, note: note);
        }
        internal void Submit(Mesh mesh, Texture texture, in NoteInstance data, string layer, int order,
            int queue = 3000, int submesh = 0, int depthWrite = 0, ArcSortGroup sortGroup = ArcSortGroup.Default,
            ArcNote note = null, Vector3 connectionEnd = default, Vector3 connectionNormal = default)
        {
            // Shared meshes and sorting layers need one native lookup per frame, not per segment.
            if (!meshBounds.TryGetValue(mesh, out var localBounds))
            {
                localBounds = mesh.bounds;
                meshBounds.Add(mesh, localBounds);
            }
            if (!sortingLayers.TryGetValue(layer, out var sortingLayer))
            {
                int id = SortingLayer.NameToID(layer);
                sortingLayer = (id, SortingLayer.GetLayerValueFromID(id));
                sortingLayers.Add(layer, sortingLayer);
            }
            EnsureSortCapacity(items.Count + 1);
            frameInputs[items.Count] = new FrameInput { Data = data, LocalBounds = localBounds, Connection = sortGroup == ArcSortGroup.Connection, ConnectionEnd = connectionEnd, ConnectionNormal = connectionNormal };
            bool arcTapModel = note is ArcArcTap;
            // At order zero the 3D transparent queue precedes ordinary 2D commands.
            // All model materials share its priority; their texture or queue cannot override camera depth.
            sortKeys[items.Count] = new SortKey { Index = items.Count, LayerValue = sortingLayer.value, Order = order,
                Queue = arcTapModel ? -1 : queue, ArcTapModel = arcTapModel,
                DistanceOrdered = layer == "Arc" && (sortGroup == ArcSortGroup.Default || sortGroup == ArcSortGroup.Connection),
                ArcGroup = sortGroup };
            items.Add(new Item { Note = note, Mesh = mesh, Texture = texture ? texture : whiteTexture,
                Layer = sortingLayer.id, LayerValue = sortingLayer.value, Order = order, Queue = queue,
                Submesh = submesh, DepthWrite = depthWrite, DepthTest = (int)(arcTapModel ? CompareFunction.Less :
                    IsFlatSprite(sortGroup) ? CompareFunction.Always : CompareFunction.LessEqual) });
        }
        private Material GetMaterial(Item item)
        {
            var key = (item.Queue,item.DepthWrite,item.DepthTest,item.ResidentTap);
            if (materials.TryGetValue(key, out var material)) return material;
            material = new Material(Resources.Load<Shader>("NoteIndirect")) { name = "Indirect notes", enableInstancing = true, renderQueue = item.Queue };
            if (item.ResidentTap) material.EnableKeyword("_RESIDENT_TAP");
            material.SetInt("_ZWrite", item.DepthWrite); material.SetInt("_ZTest", item.DepthTest);
            // Only the ArcTap mesh state uses strict depth testing and back-face culling.
            if (item.DepthTest == (int)CompareFunction.Less) material.SetInt("_Cull", (int)CullMode.Back);
            if (slideLines) material.SetTexture("_ArchTexture", slideLines);
            if (slideDots) material.SetTexture("_DotTexture", slideDots);
            materials.Add(key, material);
            return material;
        }
        // ArcSlideManager loads these with the first Slide.
        private Texture2D slideLines, slideDots;
        internal void SetSlideTextures(Texture2D lines, Texture2D dots)
        {
            slideLines = lines;
            slideDots = dots;
            foreach (var material in materials.Values)
            {
                material.SetTexture("_ArchTexture", lines);
                material.SetTexture("_DotTexture", dots);
            }
        }
        private void Upload()
        {

            skyLineDraw = skyLabelDraw = -1;
            if (items.Count == 0) { TrimInactiveDraws(0); return; }
            // Sort compact keys, keeping matrices and instance data out of the sort's copies.
            SortVisibleItems();
            var skin = ArcSkinManager.Instance;
            int lineSlot = -1, labelSlot = -1;
            if (skin && skin.SkyInputLine && skin.SkyInputLabel && sortingLayers.TryGetValue("ArcTap", out var topLayer))
            {
                labelSlot = SkyInputSlot(skin.SkyInputLabel, topLayer.value);
                // The regular pass already draws both sprites before this layer's notes.
                if (labelSlot > 0 && sortKeys[labelSlot - 1].LayerValue == topLayer.value)
                    lineSlot = SkyInputSlot(skin.SkyInputLine, topLayer.value);
                else labelSlot = -1;
            }
            // Keep transparent order: adjacent compatible items can share a draw even across sort orders.
            for (int start = 0; start < visibleItemCount;)
            {
                Item item = items[sortKeys[start].Index];
                int command = commands.Count;
                if (start == lineSlot) skyLineDraw = command;
                if (start == labelSlot) skyLabelDraw = command;
                int limit = start < lineSlot ? lineSlot : start < labelSlot ? labelSlot : visibleItemCount;
                if (command == draws.Count) draws.Add(new Draw());
                Draw draw = draws[command];
                bool wasSelected = draw.Selected;
                draw.Item = item; draw.Material = GetMaterial(item); draw.Selected = false;
                int end = start;
                do
                {
                    draw.Selected |= frameInputs[sortKeys[end].Index].Data.Options.w > .5f;
                    end++;
                } while (end < limit && item.SameDraw(items[sortKeys[end].Index]));
                commands.Add(new GraphicsBuffer.IndirectDrawIndexedArgs {
                    indexCountPerInstance = item.Mesh.GetIndexCount(item.Submesh), instanceCount = (uint)(end-start),
                    startIndex = item.Mesh.GetIndexStart(item.Submesh), baseVertexIndex = item.Mesh.GetBaseVertex(item.Submesh), startInstance = 0 });
                draw.Properties.SetInt(OffsetId, start);
                if (draw.Selected)
                {
                    draw.SelectionProperties ??= new MaterialPropertyBlock();
                    draw.SelectionProperties.SetInt(OffsetId, start);
                }
                else if (wasSelected) draw.SelectionProperties.Clear();
                start = end;
            }
            if (lineSlot == visibleItemCount) skyLineDraw = commands.Count;
            if (labelSlot == visibleItemCount) skyLabelDraw = commands.Count;
            TrimInactiveDraws(commands.Count);
            if (visibleItemCount == 0) return;
            EnsureBuffer(ref instanceBuffer, GraphicsBuffer.Target.Structured, visibleItemCount, Marshal.SizeOf<NoteInstance>());
            EnsureBuffer(ref commandBuffer, GraphicsBuffer.Target.IndirectArguments, commands.Count, GraphicsBuffer.IndirectDrawIndexedArgs.size);
            // Resident Taps upload compact geometry and IDs; generic runs retain their offsets.
            int offset = 0, uploadStart = -1;
            for (int i = 0; i <= commands.Count; i++)
            {
                bool generic = i < commands.Count && !draws[i].Item.ResidentTap;
                if (generic && uploadStart < 0) uploadStart = offset;
                if (!generic && uploadStart >= 0)
                {
                    instanceBuffer.SetData(packedInstances, uploadStart, uploadStart, offset - uploadStart);
                    uploadStart = -1;
                }
                if (i < commands.Count) offset += (int)commands[i].instanceCount;
            }
            if (residentFrame == Time.frameCount)
            {
                EnsureBuffer(ref tapFrameBuffer, GraphicsBuffer.Target.Structured, visibleItemCount, Marshal.SizeOf<TapFrame>());
                tapFrameBuffer.SetData(packedTapFrames, 0, 0, visibleItemCount);
            }
            commandBuffer.SetData(commands);
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = draws[i];
                SetProperties(draw.Properties, draw.Item.Texture, false);
                if (draw.Item.ResidentTap) BindResidentTaps(draw.Properties);
                if (draw.Selected)
                {
                    SetProperties(draw.SelectionProperties, draw.Item.Texture, true);
                    if (draw.Item.ResidentTap) BindResidentTaps(draw.SelectionProperties);
                }
            }
        }
        private void SetProperties(MaterialPropertyBlock properties, Texture texture, bool selection)
        {
            properties.SetBuffer(NotesId, instanceBuffer); properties.SetTexture(TextureId, texture);
            properties.SetFloat(SelectionId, selection ? 1 : 0);
        }
        private void TrimInactiveDraws(int count)
        {
            // Only the unused suffix needs clearing: active draws are overwritten by Upload.
            for (int i = count; i < activeDraws; i++) draws[i].Reset();
            activeDraws = count;
        }
        private static void EnsureBuffer(ref GraphicsBuffer buffer, GraphicsBuffer.Target target, int count, int stride)
        {
            if (buffer != null && buffer.count >= count) return;
            buffer?.Dispose();
            buffer = new GraphicsBuffer(target, Mathf.NextPowerOfTwo(Mathf.Max(16,count)), stride);
        }
        // Whether this frame's notes for the camera include a selected one.
        internal static bool HasSelection(Camera camera)
        {
            var owner = Instance;
            if (!owner || owner.frame != Time.frameCount || owner.cameraForFrame != camera) return false;
            for (int i = 0; i < owner.commands.Count; i++)
                if (owner.draws[i].Selected) return true;
            return false;
        }
        internal static void DrawSelection(RasterCommandBuffer command, Camera camera)
        {
            var owner = Instance;
            if (!owner || owner.frame != Time.frameCount || owner.cameraForFrame != camera) return;
            for (int i = 0; i < owner.commands.Count; i++)
            {
                Draw draw = owner.draws[i];
                if (draw.Selected) command.DrawMeshInstancedIndirect(draw.Item.Mesh, draw.Item.Submesh, draw.Material, 0,
                    owner.commandBuffer, i * GraphicsBuffer.IndirectDrawIndexedArgs.size, draw.SelectionProperties);
            }
        }
        internal static void DrawLayer(RasterCommandBuffer command, Camera camera, int layer, int first = 0, int end = int.MaxValue)
        {
            var owner = Instance;
            if (!owner || owner.frame != Time.frameCount || owner.cameraForFrame != camera) return;
            int count = Math.Min(end, owner.commands.Count);
            for (int i = first; i < count; i++)
            {
                Draw draw = owner.draws[i];
                if (draw.Item.LayerValue == layer) command.DrawMeshInstancedIndirect(draw.Item.Mesh, draw.Item.Submesh, draw.Material, 0,
                    owner.commandBuffer, i * GraphicsBuffer.IndirectDrawIndexedArgs.size, draw.Properties);
            }
        }
        private void OnDestroy()
        {
            ReleaseChartMemory();
            foreach (var material in materials.Values) Destroy(material);
            ArcNoteMeshes.Release();
            if (Instance == this) Instance = null;
        }
        internal void ReleaseChartMemory()
        {
            foreach (var draw in draws) draw.Reset();
            draws.Clear(); draws.TrimExcess(); activeDraws = 0;
            items.Clear(); items.TrimExcess(); commands.Clear(); commands.TrimExcess();
            meshBounds.Clear(); sortingLayers.Clear(); connectionPositions.Clear();
            spriteStyles.Clear(); materialStyles.Clear(); spriteGeometry.Clear();
            pickingMeshes.Clear(); stalePickingMeshes.Clear(); pickingHits.Clear(); singlePickingResults.Clear();
            pickingChart = null; cameraForFrame = null; visibleItemCount = 0; frame = -1;
            instanceBuffer?.Dispose(); commandBuffer?.Dispose();
            instanceBuffer = commandBuffer = null;
            DisposeFrameBuffers(); DisposeResidentTaps();
            frameInputs = Array.Empty<FrameInput>(); sortKeys = Array.Empty<SortKey>();
        }
    }
}
