using System;
using System.Collections;
using System.Reflection;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

public class ArcHeadSortingTests
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private GameObject owner;
    private ArcNoteRenderer renderer;
    private object visual;

    [SetUp]
    public void SetUp()
    {
        owner = new GameObject("Arc head sorting regression");
        owner.SetActive(false);
        renderer = owner.AddComponent<ArcNoteRenderer>();
        Type visualType = typeof(ArcNoteRenderer).Assembly.GetType("Arcade.Gameplay.ArcArcVisual", true);
        visual = Activator.CreateInstance(visualType, true);
        Set(visual, "arc", new ArcArc
        {
            Timing = 1000, EndTiming = 2000, XStart = .5f, YStart = .5f,
            LineType = ArcLineType.FalseNotVoid
        });
        Set(visual, "headEnable", true);
    }

    [TearDown]
    public void TearDown()
    {
        // EditMode owns the native resources synchronously; the player releases them on destruction.
        typeof(ArcNoteRenderer).GetMethod("ReleaseChartMemory", InstanceMembers, null, Type.EmptyTypes, null)
            .Invoke(renderer, null);
        var materials = (IDictionary)Get(renderer, "materials");
        foreach (Material material in materials.Values) Object.DestroyImmediate(material);
        materials.Clear();
        Type meshes = typeof(ArcNoteRenderer).Assembly.GetType("Arcade.Gameplay.ArcNoteMeshes", true);
        foreach (FieldInfo field in meshes.GetFields(BindingFlags.Static | BindingFlags.NonPublic))
            if (field.FieldType == typeof(Mesh))
            {
                var mesh = (Mesh)field.GetValue(null);
                if (mesh) Object.DestroyImmediate(mesh);
            }
        var sprites = (IDictionary)meshes.GetField("sprites", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        foreach (Mesh mesh in sprites.Values) if (mesh) Object.DestroyImmediate(mesh);
        sprites.Clear();
        Object.DestroyImmediate(owner);
    }

    [TestCase(-.021f, false, -2)]
    [TestCase(.021f, false, 6)]
    [TestCase(-.021f, true, 6)]
    [TestCase(.021f, true, -2)]
    [TestCase(-.004f, false, 2)]
    [TestCase(.004f, false, 2)]
    public void HeadUsesWorldDepthAndTruncatesTowardZero(float worldZ, bool fromBack, int expectedOrder)
    {
        Set(renderer, "viewOnBack", fromBack);
        SubmitHead(Matrix4x4.Translate(new Vector3(0, 0, worldZ)));
        Assert.That(OnlyOrder(), Is.EqualTo(expectedOrder));
    }

    [TestCase(ArcLineType.TrueIsVoid, .15f, .14f)]
    [TestCase(ArcLineType.FalseNotVoid, .9f, .9f)]
    public void HeadKeepsNativeCrossSection(ArcLineType type, float width, float thickness)
    {
        ((ArcArc)Get(visual, "arc")).LineType = type;
        SubmitHead(Matrix4x4.identity);
        var inputs = (Array)Get(renderer, "frameInputs");
        var matrix = (Matrix4x4)Get(Get(inputs.GetValue(0), "Data"), "Transform");
        Assert.That(matrix.m00, Is.EqualTo(width).Within(.000001f));
        Assert.That(matrix.m11, Is.EqualTo(thickness).Within(.000001f));
        Assert.That(matrix.m22, Is.EqualTo(width).Within(.000001f));
    }

    [Test]
    public void HeadSortIncludesClippedOffsetAndParentTransform()
    {
        // A quarter turn maps a clipped head's local X movement into world Z.
        Matrix4x4 parent = Matrix4x4.identity;
        parent.m00 = parent.m22 = 0;
        parent.m02 = -1;
        parent.m20 = 1;
        parent.m23 = -3;
        visual.GetType().GetProperty("HeadOffset", InstanceMembers)
            .SetValue(visual, new Vector3(1.25f, 0, 0));
        SubmitHead(parent);
        Assert.That(OnlyOrder(), Is.EqualTo(-348));
    }

    [Test]
    public void HeadsWithinTheSameLayerSortByIncreasingWorldDepth()
    {
        SubmitHead(Matrix4x4.Translate(new Vector3(0, 0, -.121f)));
        SubmitHead(Matrix4x4.Translate(new Vector3(0, 0, -.101f)));
        var items = (IList)Get(renderer, "items");
        Assert.That(Get(items[0], "LayerValue"), Is.EqualTo(Get(items[1], "LayerValue")));
        Assert.That((int)Get(items[0], "Order"), Is.LessThan((int)Get(items[1], "Order")));
    }

    [Test]
    public void FinalIndirectDrawKeepsNearerArcHeadVisibleWhenCameraDepthDisagrees()
    {
        Assert.That(SystemInfo.graphicsDeviceType, Is.Not.EqualTo(GraphicsDeviceType.Null));
        Assert.That(SystemInfo.supportsInstancing, Is.True);
        var shader = Resources.Load<Shader>("NoteIndirect");
        Assert.That(shader && shader.isSupported, Is.True);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Arc.prefab");
        var skin = prefab.GetComponent<ArcArcRenderer>();
        Assert.That(skin.DefaultTexture, Is.Not.Null);
        visual.GetType().GetProperty("HeadHighColor", InstanceMembers).SetValue(visual, Color.red);
        visual.GetType().GetProperty("HeadLowColor", InstanceMembers).SetValue(visual, Color.red);
        object farVisual = Activator.CreateInstance(visual.GetType(), true);
        Set(farVisual, "arc", new ArcArc
        {
            Timing = 1000, EndTiming = 2000, XStart = .5f, YStart = .5f,
            LineType = ArcLineType.FalseNotVoid
        });
        Set(farVisual, "headEnable", true);
        farVisual.GetType().GetProperty("HeadHighColor", InstanceMembers).SetValue(farVisual, Color.green);
        farVisual.GetType().GetProperty("HeadLowColor", InstanceMembers).SetValue(farVisual, Color.green);

        var camera = owner.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = .8f;
        camera.aspect = 1;
        camera.nearClipPlane = .01f;
        camera.farClipPlane = 20;
        Vector3 hit = new Vector3(ArcAlgorithm.ArcXToWorld(.5f), ArcAlgorithm.ArcYToWorld(.5f), 0);
        camera.transform.position = hit + new Vector3(0, 3, 5);
        camera.transform.LookAt(hit);
        Set(renderer, "cameraPosition", camera.transform.position);
        Set(renderer, "cameraForward", camera.transform.forward);
        Set(renderer, "orthographic", true);
        GeometryUtility.CalculateFrustumPlanes(camera, (Plane[])Get(renderer, "frustum"));

        var target = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        target.Create();
        try
        {
            Color32[] near = RenderHeads(camera, target, skin, farVisual, false, false);
            Color32[] corrected = RenderHeads(camera, target, skin, farVisual, true, false);
            Color32[] former = RenderHeads(camera, target, skin, farVisual, true, true);
            long nearRed = 0, correctedRed = 0, formerRed = 0;
            for (int i = 0; i < near.Length; i++)
                if (near[i].r > 25)
                {
                    nearRed += near[i].r;
                    correctedRed += corrected[i].r;
                    formerRed += former[i].r;
                }
            TestContext.WriteLine($"Head overlap red sums: isolated={nearRed}, corrected={correctedRed}, former={formerRed}.");
            Assert.That(nearRed, Is.GreaterThan(1000), "The actual nearer Arc head must draw visible pixels.");
            Assert.That(correctedRed, Is.GreaterThanOrEqualTo(nearRed * .98), "The head nearer in world Z must retain its visible red pixels.");
            Assert.That(formerRed, Is.LessThan(correctedRed - 100), "Restoring the old constant head order must reproduce coverage by the other head.");
        }
        finally { target.Release(); Object.DestroyImmediate(target); }
    }

    private Color32[] RenderHeads(Camera camera, RenderTexture target, ArcArcRenderer skin, object farVisual, bool includeFar, bool formerOrder)
    {
        var items = (IList)Get(renderer, "items");
        items.Clear();
        ((IList)Get(renderer, "commands")).Clear();
        Set(renderer, "visibleItemCount", 0);
        // The red head is nearer in world Z but its lower Y puts it farther along the camera's axis.
        // Both heads retain a substantial overlap in the image.
        Matrix4x4 nearParent = Matrix4x4.Translate(new Vector3(0, -.03f, -.101f));
        Matrix4x4 farParent = Matrix4x4.Translate(new Vector3(0, .03f, -.121f));
        typeof(ArcNoteRenderer).GetMethod("SubmitHead", InstanceMembers, null,
            new[] { visual.GetType(), typeof(Matrix4x4), typeof(Texture) }, null).Invoke(renderer,
            new[] { visual, (object)nearParent, skin.DefaultTexture });
        if (includeFar)
        {
            typeof(ArcNoteRenderer).GetMethod("SubmitHead", InstanceMembers, null,
                new[] { visual.GetType(), typeof(Matrix4x4), typeof(Texture) }, null).Invoke(renderer,
                new[] { farVisual, (object)farParent, skin.DefaultTexture });
            if (formerOrder)
            {
                // Restore only the former keys; keep geometry, material and GPU data identical.
                var keys = (Array)Get(renderer, "sortKeys");
                for (int i = 0; i < items.Count; i++)
                {
                    object item = items[i];
                    Set(item, "Order", 1);
                    items[i] = item;
                    object key = keys.GetValue(i);
                    Set(key, "Order", 1);
                    keys.SetValue(key, i);
                }
            }
        }
        typeof(ArcNoteRenderer).GetMethod("Upload", InstanceMembers).Invoke(renderer, null);
        Assert.That(renderer.VisibleInstanceCount, Is.EqualTo(includeFar ? 2 : 1));
        Assert.That(renderer.DrawCount, Is.EqualTo(1), "Both heads should retain the existing single indirect batch.");
        var sortedKeys = (Array)Get(renderer, "sortKeys");
        Assert.That(Get(sortedKeys.GetValue(0), "Index"), Is.EqualTo(includeFar && !formerOrder ? 1 : 0),
            "World-Z order and the former camera-distance order must disagree for this fixture.");
        return ReadDraws(camera, target);
    }

    private Color32[] ReadDraws(Camera camera, RenderTexture target, int maxDraws = int.MaxValue)
    {
        var draws = (IList)Get(renderer, "draws");
        var arguments = (GraphicsBuffer)Get(renderer, "commandBuffer");
        var command = new CommandBuffer { name = "Note overlap regression" };
        try
        {
            command.SetRenderTarget(target);
            command.ClearRenderTarget(true, true, Color.black);
            command.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
            for (int i = 0; i < Math.Min(renderer.DrawCount, maxDraws); i++)
            {
                object draw = draws[i], item = Get(draw, "Item");
                command.DrawMeshInstancedIndirect((Mesh)Get(item, "Mesh"), (int)Get(item, "Submesh"),
                    (Material)Get(draw, "Material"), 0, arguments, i * GraphicsBuffer.IndirectDrawIndexedArgs.size,
                    (MaterialPropertyBlock)Get(draw, "Properties"));
            }
            Graphics.ExecuteCommandBuffer(command);
        }
        finally { command.Release(); }
        RenderTexture previous = RenderTexture.active;
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);
        try
        {
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            return pixels.GetPixels32();
        }
        finally { RenderTexture.active = previous; Object.DestroyImmediate(pixels); }
    }

    private void SubmitHead(Matrix4x4 parent)
        => typeof(ArcNoteRenderer).GetMethod("SubmitHead", InstanceMembers, null,
            new[] { visual.GetType(), typeof(Matrix4x4), typeof(Texture) }, null)
            .Invoke(renderer, new[] { visual, (object)parent, Texture2D.whiteTexture });

    [Test]
    public void GameplayCameraInterleavesSkySpritesWithIndirectGeometry()
    {
        var cameraObject = new GameObject("Sky input sorting camera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.enabled = false;
        camera.transform.position = Vector3.back * 4;
        camera.orthographic = true;
        camera.orthographicSize = 1;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.cullingMask = 1 << 30;
        var sky = owner.AddComponent<ArcSkinManager>();
        var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 2, 2), Vector2.one * .5f, 1);
        var line = SkySprite("Sky input line", -.5f, Color.red, 1, 4);
        var label = SkySprite("Sky input label", .5f, Color.blue, 2, 8);
        var target = new RenderTexture(64, 64, 24);
        var sample = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        var active = RenderTexture.active;
        var previousRenderer = typeof(ArcNoteRenderer).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var previousSkin = ArcSkinManager.Instance;
        try
        {
            camera.targetTexture = target;
            camera.aspect = 1;
            sky.SkyInputLine = line;
            sky.SkyInputLabel = label;
            typeof(ArcSkinManager).GetProperty("Instance").SetValue(null, sky);
            typeof(ArcNoteRenderer).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, renderer);
            Set(renderer, "cameraForFrame", camera);
            Set(renderer, "frame", Time.frameCount);
            Set(renderer, "orthographic", true);
            Set(renderer, "cameraPosition", camera.transform.position);
            Set(renderer, "cameraForward", camera.transform.forward);
            GeometryUtility.CalculateFrustumPlanes(camera, (Plane[])Get(renderer, "frustum"));
            Check(0, Color.red, Color.blue);
            Check(1, Color.green, Color.blue);
            Check(3, Color.green, Color.green);
            Check(0, Color.red, Color.green, nearerNoteOnRight: true);
            label.transform.position = line.transform.position;
            Check(0, Color.blue, Color.green);
        }
        finally
        {
            typeof(ArcSkinManager).GetProperty("Instance").SetValue(null, previousSkin);
            typeof(ArcNoteRenderer).GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, previousRenderer);
            RenderTexture.active = active;
            camera.targetTexture = null;
            Object.DestroyImmediate(line.gameObject); Object.DestroyImmediate(label.gameObject);
            Object.DestroyImmediate(sprite); Object.DestroyImmediate(sample);
            Object.DestroyImmediate(target); Object.DestroyImmediate(cameraObject);
        }

        SpriteRenderer SkySprite(string name, float x, Color color, int order, uint mask)
        {
            var go = new GameObject(name);
            go.layer = 30;
            go.transform.position = Vector3.right * x;
            go.transform.localScale = new Vector3(.5f, 1, 1);
            var result = go.AddComponent<SpriteRenderer>();
            result.sprite = sprite; result.color = color;
            result.sortingLayerName = "ArcTap"; result.sortingOrder = order;
            result.renderingLayerMask = mask;
            return result;
        }

        void Check(int order, Color left, Color right, bool nearerNoteOnRight = false)
        {
            ((IList)Get(renderer, "items")).Clear();
            ((IList)Get(renderer, "commands")).Clear();
            var submit = typeof(ArcNoteRenderer).GetMethod("SubmitSprite", InstanceMembers, null,
                new[] { typeof(Sprite), typeof(Matrix4x4), typeof(Color), typeof(string), typeof(int), typeof(int) }, null);
            submit.Invoke(renderer, new object[] { sprite, Matrix4x4.identity, Color.green, "ArcTap", order, 3000 });
            if (nearerNoteOnRight)
                submit.Invoke(renderer, new object[] { sprite, label.transform.localToWorldMatrix, Color.green, "ArcTap", 3, 3000 });
            typeof(ArcNoteRenderer).GetMethod("Upload", InstanceMembers).Invoke(renderer, null);
            camera.Render();
            RenderTexture.active = target;
            sample.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
            CheckPixel(sample.GetPixel(16, 32), left);
            CheckPixel(sample.GetPixel(48, 32), right);
        }

        void CheckPixel(Color pixel, Color expected)
        {
            Assert.That(Vector3.Dot(new Vector3(pixel.r, pixel.g, pixel.b), new Vector3(expected.r, expected.g, expected.b)),
                Is.GreaterThan(.8f), $"Expected {expected}, rendered {pixel}.");
            Assert.That(pixel.r + pixel.g + pixel.b, Is.LessThan(1.25f));
        }
    }

    [TestCase(false, .9f, .9f, 2)]
    [TestCase(true, .15f, .14f, 1)]
    public void SegmentKeepsNativeCrossSectionAndShadowOrder(bool trace, float width, float thickness, int color)
    {
        SubmitSegment(Vector3.zero, Vector3.back, new ArcArc { Timing = 1000, EndTiming = 2000 }, trace, width, color);
        var items = (IList)Get(renderer, "items");
        Assert.That(items.Count, Is.EqualTo(3), "Both faces and one shadow, with no extra instance.");
        var inputs = (Array)Get(renderer, "frameInputs");
        for (int i = 0; i < 2; ++i)
        {
            var matrix = (Matrix4x4)Get(Get(inputs.GetValue(i), "Data"), "Transform");
            Assert.That(matrix.m00, Is.EqualTo(width).Within(.000001f));
            Assert.That(matrix.m11, Is.EqualTo(thickness).Within(.000001f));
        }
        Assert.That((int)Get(items[2], "Order"), Is.EqualTo(color));
    }

    [TestCase(0f, 1f, 0, false)]
    [TestCase(1f, 0f, 0, true)]
    [TestCase(0f, 1f, 1000, false)]
    [TestCase(0f, 1f, 1000, true)]
    public void SolidArcSamplesNativeTextureEdges(float fromX, float toX, int duration, bool highlight)
    {
        var note = new ArcArc { Timing = 147986, EndTiming = 147986 + duration };
        SubmitSegment(new Vector3(fromX, 0, 0), new Vector3(toX, 0, -duration), note, false, .9f, 1,
            highlight: highlight);
        var items = (IList)Get(renderer, "items");
        var inputs = (Array)Get(renderer, "frameInputs");
        Assert.That(items.Count, Is.EqualTo(duration == 0 ? 2 : 3));
        for (int i = 0; i < items.Count - 1; i++)
        {
            var mesh = (Mesh)Get(items[i], "Mesh");
            int face = (int)Get(items[i], "Submesh");
            var uvTransform = (Vector4)Get(Get(inputs.GetValue(i), "Data"), "UvTransform");
            var vertices = mesh.vertices;
            var uv = mesh.uv;
            foreach (int vertex in mesh.GetTriangles(face))
            {
                bool ridge = vertices[vertex].x == 0;
                float expectedU = ridge == (face == 1) ? 1f : 0f;
                Assert.That(uv[vertex].x * uvTransform.x + uvTransform.z, Is.EqualTo(expectedU));
                Assert.That(uv[vertex].y * uvTransform.y + uvTransform.w, Is.EqualTo(vertices[vertex].z));
            }
        }
    }

    [TestCase(1.250f, .375f, 0f, 0, false, new[] { 1, 0 })]
    [TestCase(.375f, 1.250f, 0f, 0, false, new[] { 2, 0 })]
    [TestCase(1.250f, .375f, .5f, 0, false, new[] { 1, 2, 0 })]
    [TestCase(1.250f, .375f, 0f, 2, false, new[] { 1, 2, 0 })]
    [TestCase(1.250f, .375f, 0f, 0, true, new[] { 1, 2, 0 })]
    public void HorizontalSlamSubmitsDirectionalBodyAndIndependentShadow(float fromX, float toX, float toY,
        int duration, bool trace, int[] expectedSubmeshes)
    {
        var note = new ArcArc { Timing = 147986, EndTiming = 147986 + duration };
        var from = new Vector3(ArcAlgorithm.ArcXToWorld(fromX), ArcAlgorithm.ArcYToWorld(0), 0);
        var to = new Vector3(ArcAlgorithm.ArcXToWorld(toX), ArcAlgorithm.ArcYToWorld(toY), -duration);
        SubmitSegment(from, to, note, trace, trace ? .15f : .9f, 1);
        var items = (IList)Get(renderer, "items");
        Assert.That(items.Count, Is.EqualTo(expectedSubmeshes.Length));
        for (int i = 0; i < items.Count; i++)
            Assert.That(Get(items[i], "Submesh"), Is.EqualTo(expectedSubmeshes[i]));
    }

    private void SubmitSegment(Vector3 from, Vector3 to, ArcArc note, bool trace, float width, int color,
        Color? tint = null, bool highlight = false)
    {
        Type type = typeof(ArcNoteRenderer).Assembly.GetType("Arcade.Gameplay.ArcSegmentData", true);
        object segment = Activator.CreateInstance(type, true);
        type.GetMethod("BuildSegment").Invoke(segment, new object[] { from, to, width, (float)note.Timing, (float)note.EndTiming, 0f });
        Set(segment, "Enable", true);
        Set(segment, "IsTrace", trace);
        Set(segment, "Highlight", highlight);
        Set(segment, "HighColor", tint ?? Color.white);
        Set(segment, "LowColor", tint ?? Color.white);
        type.GetMethod("Submit").Invoke(segment, new object[] { renderer, Matrix4x4.identity,
            Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture, color, note, Color.black, 0f });
    }

    private static readonly MethodInfo SubmitGroundQuad = typeof(ArcNoteRenderer).GetMethod("SubmitGroundNote", InstanceMembers, null,
        new[] { typeof(Matrix4x4), typeof(Mesh), typeof(Texture), typeof(bool), typeof(float), typeof(float),
            typeof(float), typeof(int), typeof(int), typeof(ArcNote) }, null);

    private void GroundQuad(ArcNote note, Texture texture, float z = 0)
    {
        SubmitGroundQuad.Invoke(renderer, new object[] { Matrix4x4.Translate(Vector3.forward * z), Resources.GetBuiltinResource<Mesh>("Quad.fbx"),
            texture, false, 1f, 0f, 1f, note is ArcHold ? 1 : 0, 3000, note });
    }

    private void Upload() => typeof(ArcNoteRenderer).GetMethod("Upload", InstanceMembers).Invoke(renderer, null);

    [TestCase(false)]
    [TestCase(true)]
    public void FlatOverlapGroundNotesSharePriorityAcrossCameraDistances(bool holds)
    {
        GroundQuad(holds ? (ArcNote)new ArcHold() : new ArcTap(), Texture2D.whiteTexture, 1);
        GroundQuad(holds ? (ArcNote)new ArcHold() : new ArcTap(), Texture2D.whiteTexture, 9);
        Upload();
        var sorted = (Array)Get(renderer, "sortKeys");
        Assert.That(renderer.VisibleInstanceCount, Is.EqualTo(2));
        Assert.That(Get(sorted.GetValue(0), "Index"), Is.EqualTo(0));
        Assert.That(Get(sorted.GetValue(1), "Index"), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FlatOverlapFollowsTheEightCommandQueue(bool traceFirst)
    {
        Set(renderer, "whiteTexture", Texture2D.whiteTexture);
        var hold = new ArcHold();
        var tap = new ArcTap();
        GroundQuad(hold, Texture2D.whiteTexture);
        GroundQuad(tap, Texture2D.whiteTexture);
        var red = new ArcArc { Timing = 1000, EndTiming = 1050 };
        var trace = new ArcArc { Timing = 1000, EndTiming = 1050, LineType = ArcLineType.TrueIsVoid };
        ArcArc first = traceFirst ? trace : red, second = traceFirst ? red : trace;
        foreach (var note in new[] { first, second })
            SubmitSegment(Vector3.zero, Vector3.back, note, note == trace, note == trace ? .15f : .9f,
                1, note == trace ? Color.black : Color.red);
        Upload();
        var keys = (Array)Get(renderer, "sortKeys");
        var items = (IList)Get(renderer, "items");
        Assert.That(renderer.VisibleInstanceCount, Is.EqualTo(8));
        // Hold, Tap, both shadows, both left faces, both right faces.
        int[] expected = { 0, 1, 4, 7, 2, 5, 3, 6 };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(Get(keys.GetValue(i), "Index"), Is.EqualTo(expected[i]), $"Draw position {i}");
            Assert.That(Get(items[i], "DepthTest"), Is.EqualTo((int)CompareFunction.Always));
            Assert.That(Get(items[i], "DepthWrite"), Is.EqualTo(0));
        }
        var camera = owner.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = .5f;
        camera.aspect = 1;
        camera.transform.SetPositionAndRotation(new Vector3(0, 5, -.5f), Quaternion.LookRotation(Vector3.down, Vector3.forward));
        var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        target.Create();
        try
        {
            // Both right halves cover this pixel, just off the center ridge.
            var pixel = ReadDraws(camera, target)[32 * 64 + 34];
            Assert.That(pixel.r, traceFirst ? Is.GreaterThan(20) : Is.LessThan(5));
            Assert.That(pixel.g, Is.LessThan(5));
            TestContext.WriteLine($"traceFirst={traceFirst} overlap={pixel}");
        }
        finally { target.Release(); Object.DestroyImmediate(target); }
    }

    [TestCase(30, 0x25938368u)]
    [TestCase(31, 0x864ee3c0u)]
    [TestCase(32, 0xca81a691u)]
    [TestCase(48, 0xc19b3bb5u)]
    [TestCase(127, 0xfa0995aau)]
    [TestCase(999, 0x5c8d34c0u)]
    [TestCase(1000, 0xaaea0525u)]
    [TestCase(1001, 0x50f7b4afu)]
    [TestCase(2048, 0xc6238c6bu)]
    public void FlatOverlapMatchesNativePartition(int count, uint expected)
    {
        uint state = 17;
        var tap = new ArcTap();
        var mesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var args = new object[] { Matrix4x4.identity, mesh, Texture2D.whiteTexture, false, 1f, 0f, 1f, 0, 3000, tap };
        for (int i = 0; i < count; i++)
        {
            SubmitGroundQuad.Invoke(renderer, args);
            state = unchecked(state * 1664525u + 1013904223u);
            var keys = (Array)Get(renderer, "sortKeys");
            var key = keys.GetValue(i);
            Set(key, "Order", (int)((state >> 16) % 9));
            keys.SetValue(key, i);
        }
        Upload();
        Assert.That(renderer.VisibleInstanceCount, Is.EqualTo(count));
        Assert.That(renderer.DrawCount, Is.EqualTo(1));
        uint hash = 2166136261;
        var sorted = (Array)Get(renderer, "sortKeys");
        for (int i = 0; i < count; i++)
            hash = unchecked((hash ^ (uint)(int)Get(sorted.GetValue(i), "Index")) * 16777619u);
        Assert.That(hash, Is.EqualTo(expected));
    }

    [TestCase(false, -1f, false)]
    [TestCase(true, -1f, false)]
    [TestCase(true, 1f, false)]
    [TestCase(true, -1f, true)]
    [TestCase(true, 1f, true)]
    public void FlatOverlapReadsBackColorWithExistingDepth(bool writer, float writerZ, bool formerState)
    {
        var camera = owner.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        camera.orthographicSize = 1;
        camera.aspect = 1;
        camera.transform.position = Vector3.back * 4;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 10;
        var target = new RenderTexture(32, 32, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var red = new Texture2D(1, 1);
        target.Create();
        try
        {
            if (writer)
            {
                // A foreground model pre-populates the camera depth attachment before ordinary sprites.
                var submit = typeof(ArcNoteRenderer).GetMethod("Submit", InstanceMembers);
                var dataType = submit.GetParameters()[2].ParameterType.GetElementType();
                object data = dataType.GetMethod("Create").Invoke(null, new object[] {
                    Matrix4x4.Translate(Vector3.forward * writerZ), 3, false });
                Set(data, "HighColor", new Vector4(0, 0, 1, 1));
                submit.Invoke(renderer, new object[] { Resources.GetBuiltinResource<Mesh>("Quad.fbx"),
                    Texture2D.whiteTexture, data, "Grid", 0, 3000, 0, 1, Type.Missing, null, Vector3.zero, Vector3.zero });
            }
            red.SetPixel(0, 0, Color.red);
            red.Apply();
            GroundQuad(new ArcTap(), red);
            Upload();
            Assert.That(renderer.DrawCount, Is.EqualTo(writer ? 2 : 1));
            if (writer)
                Assert.That((Color)ReadDraws(camera, target, 1)[16 * 32 + 16], Is.EqualTo(Color.blue));
            if (formerState)
            {
                var draws = (IList)Get(renderer, "draws");
                ((Material)Get(draws[renderer.DrawCount - 1], "Material")).SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }
            var pixel = ReadDraws(camera, target)[16 * 32 + 16];
            TestContext.WriteLine($"writer={writer} z={writerZ} former={formerState} center={pixel}");
            Assert.That((Color)pixel, Is.EqualTo(formerState && writerZ < 0 ? Color.blue : Color.red));
        }
        finally { target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(red); }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void ArcTapCoplanarFacesKeepFirstColor(bool sfx, bool reverse)
    {
        WithArcTapCamera(Vector3.back * 8, Vector3.forward, (camera, target, material) =>
        {
            var first = reverse ? Color.blue : Color.red;
            SubmitTestArcTap(Vector3.zero, first, .5f, sfx);
            SubmitTestArcTap(Vector3.zero, reverse ? Color.red : Color.blue, .5f, sfx);
            Upload();
            if (!sfx) Assert.That(renderer.DrawCount, Is.EqualTo(1));
            Color32 center = ReadDraws(camera, target)[32 * 64 + 32];
            TestContext.WriteLine($"sfx={sfx} reverse={reverse} coplanar={center}");
            Assert.That(reverse ? center.b : center.r, Is.EqualTo(128).Within(2));
            Assert.That(reverse ? center.r : center.b, Is.Zero);
        });
    }

    [Test]
    public void ArcTapInsideCubeCullsTheExitFace()
    {
        WithArcTapCamera(Vector3.zero, Vector3.forward, (camera, target, material) =>
        {
            SubmitTestArcTap(Vector3.zero, Color.red, 1);
            Upload();
            int center = 32 * 64 + 32;
            Assert.That(ReadDraws(camera, target)[center].r, Is.Zero);
            var draw = ((IList)Get(renderer, "draws"))[0];
            ((Material)Get(draw, "Material")).SetInt("_Cull", (int)CullMode.Off);
            Assert.That(ReadDraws(camera, target)[center].r, Is.EqualTo(255));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ArcTapObliqueOverlapUsesViewDepth(bool reverse)
    {
        var forward = new Vector3(1, 0, .1f).normalized;
        WithArcTapCamera(-8 * forward, forward, (camera, target, material) =>
        {
            // Near is further along world Z. Both front-facing ends cover the center pixel.
            var near = new Vector3(-.5f, 0, .05f);
            if (reverse) SubmitTestArcTap(-near, Color.red, .5f);
            SubmitTestArcTap(near, Color.blue, .5f);
            if (!reverse) SubmitTestArcTap(-near, Color.red, .5f);
            Upload();
            var keys = (Array)Get(renderer, "sortKeys");
            Assert.That(Get(keys.GetValue(0), "Index"), Is.EqualTo(reverse ? 0 : 1));
            Assert.That(renderer.DrawCount, Is.EqualTo(1));
            var center = ReadDraws(camera, target)[32 * 64 + 32];
            TestContext.WriteLine($"reverse={reverse} oblique={center}");
            Assert.That(center.r, Is.EqualTo(64).Within(2));
            Assert.That(center.b, Is.EqualTo(128).Within(2));
        });
    }

    [TestCase(31, 0x864ee3c0u)]
    [TestCase(1001, 0x50f7b4afu)]
    public void ArcTapTiedDepthsFollowNativePartition(int count, uint expected)
    {
        WithArcTapCamera(Vector3.back * 8, Vector3.forward, (camera, target, material) =>
        {
            uint state = 17;
            for (int i = 0; i < count; i++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                float z = -.25f * ((state >> 16) % 9);
                SubmitTestArcTap(Vector3.forward * z, Color.white, .5f);
            }
            Upload();
            Assert.That(renderer.VisibleInstanceCount, Is.EqualTo(count));
            Assert.That(renderer.DrawCount, Is.EqualTo(1));
            uint hash = 2166136261;
            var keys = (Array)Get(renderer, "sortKeys");
            for (int i = 0; i < count; i++)
                hash = unchecked((hash ^ (uint)(int)Get(keys.GetValue(i), "Index")) * 16777619u);
            Assert.That(hash, Is.EqualTo(expected));
        });
    }

    [Test]
    public void ArcTapOpaqueAndMarkedSubmeshesUseTheirOwnQueues()
    {
        WithArcTapCamera(Vector3.back * 8, Vector3.forward, (camera, target, material) =>
        {
            var core = new Material(material);
            try
            {
                core.SetFloat("_TransparentMesh", 1);
                ArcArcManager.Instance.SfxArcTapCoreMaterial = core;
                SubmitTestArcTap(Vector3.forward, Color.red, 1, true);
                SubmitTestArcTap(Vector3.back, new Color(0, 0, 1, .5f), 1);
                Upload();
                var keys = (Array)Get(renderer, "sortKeys");
                Assert.That(Get(keys.GetValue(0), "Order"), Is.EqualTo(-11)); // solid SFX shell
                Assert.That(Get(keys.GetValue(1), "Order"), Is.EqualTo(0)); // explicitly transparent core
                Assert.That(Get(keys.GetValue(1), "Index"), Is.EqualTo(1));
                Assert.That(Get(keys.GetValue(2), "Order"), Is.EqualTo(0)); // tint alpha
            }
            finally { Object.DestroyImmediate(core); }
        });
    }

    private void SubmitTestArcTap(Vector3 center, Color tint, float alpha, bool sfx = false)
    {
        var tap = new ArcArcTap { Arc = new ArcArc { Effect = sfx ? "test_wav" : "none" },
            Enable = true, TintColor = tint, Alpha = alpha };
        Set(tap, "layerPosition", center - .05f * Vector3.up);
        typeof(ArcNoteRenderer).GetMethod("SubmitArcTap", InstanceMembers).Invoke(renderer, new object[] { tap });
    }

    private void WithArcTapCamera(Vector3 position, Vector3 forward, Action<Camera, RenderTexture, Material> check)
    {
        var camera = owner.AddComponent<Camera>();
        camera.enabled = false;
        camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward));
        camera.nearClipPlane = .01f;
        camera.farClipPlane = 30;
        camera.aspect = 1;
        camera.fieldOfView = 16;
        Set(renderer, "cameraPosition", position);
        Set(renderer, "cameraForward", forward);
        GeometryUtility.CalculateFrustumPlanes(camera, (Plane[])Get(renderer, "frustum"));
        var manager = owner.AddComponent<ArcArcManager>();
        var previous = ArcArcManager.Instance;
        var material = new Material(Shader.Find("Arcade/ArcTap")) { mainTexture = Texture2D.whiteTexture };
        var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        try
        {
            typeof(ArcArcManager).GetProperty("Instance").SetValue(null, manager);
            manager.ArcTapMaterial = manager.SfxArcTapNoteMaterial = manager.SfxArcTapCoreMaterial = material;
            Set(renderer, "arcLayerMatrix", Matrix4x4.identity);
            Set(renderer, "normalTapSubmeshes", 1);
            Set(renderer, "sfxTapSubmeshes", 2);
            target.Create();
            check(camera, target, material);
        }
        finally
        {
            typeof(ArcArcManager).GetProperty("Instance").SetValue(null, previous);
            target.Release();
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(material);
        }
    }

    private int OnlyOrder()
    {
        var items = (IList)Get(renderer, "items");
        Assert.That(items.Count, Is.EqualTo(1));
        Assert.That(Get(items[0], "DepthWrite"), Is.EqualTo(0));
        Assert.That(Get(items[0], "DepthTest"), Is.EqualTo(4));
        return (int)Get(items[0], "Order");
    }

    private static object Get(object target, string name)
        => target.GetType().GetField(name, InstanceMembers).GetValue(target);

    private static void Set(object target, string name, object value)
        => target.GetType().GetField(name, InstanceMembers).SetValue(target, value);
}
