using System.Collections.Concurrent;
using System.Reflection;
using Avalonia.Input;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.Models.Data.SettingContexts;
using TypeDTK.View.Viewer;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares.Interfaces;
using TypeOTKTest.TypeTest;
using GL = OpenTK.Graphics.OpenGL4.GL;

namespace TypeDTKTest;

public class ViewerRemovalTests
{
    [Fact]
    public void EmbeddedKeyboard_MapsPhysicalKeysAndReportsPressAndReleaseAcrossFrames()
    {
        var (viewer, runtime) = CreateViewerWithRuntime(useEditorRuntime: true);
        try
        {
            var desktop = Assert.Single(runtime.Context.Modules, module => module.GetType().Name == "ViewerDesktopModule");
            desktop.GetType().GetMethod("LoadExtensions", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(desktop, new object[] { runtime });
            var keyboard = (IKeyboardHardware)runtime.Context.Hardwares[typeof(IKeyboardHardware)];
            var translate = keyboard.GetType().GetMethod("Translate");
            Assert.Equal(KeyboardKey.Up, translate.Invoke(null, new object[] { PhysicalKey.ArrowUp }));
            Assert.Equal(KeyboardKey.Z, translate.Invoke(null, new object[] { PhysicalKey.Z }));
            Assert.Equal(KeyboardKey.KeyPadAdd, translate.Invoke(null, new object[] { PhysicalKey.NumPadAdd }));
            Assert.Equal(KeyboardKey.Unknown, translate.Invoke(null, new object[] { PhysicalKey.MediaPlayPause }));

            var update = keyboard.GetType().GetMethod("SetState");
            void Draw(params KeyboardKey[] keys) => update.Invoke(keyboard, new object[] { keys });

            Draw(KeyboardKey.Up);
            Assert.True(keyboard.CurrentKeyDownEvent(KeyboardKey.Up));
            Assert.True(keyboard.OldKeyUpEvent(KeyboardKey.Up));
            Draw(KeyboardKey.Up);
            Assert.True(keyboard.OldKeyDownEvent(KeyboardKey.Up));
            Draw();
            Assert.True(keyboard.CurrentKeyUpEvent(KeyboardKey.Up));
            Assert.True(keyboard.OldKeyDownEvent(KeyboardKey.Up));
            Draw();
            Assert.True(keyboard.OldKeyUpEvent(KeyboardKey.Up));
        }
        finally
        {
            viewer.GetType().GetMethod("Close").Invoke(viewer, null);
        }
    }

    [Fact]
    public void Close_ReleasesViewerGraphicsAndModuleResources()
    {
        var host = Utility.CreateTypeO(update: _ => { });
        host.Context.Game.RunSynchronously = false;
        host.Start();
        using var window = Utility.CreateTKWindow(host);
        var (viewer, runtime) = CreateViewerWithRuntime(useEditorRuntime: true);
        var editor = Utility.GetProperty<Game>(viewer, "Game");
        Utility.SetProperty(editor, "ShaderBasePath", AppContext.BaseDirectory);
        var settings = ViewModelBase.ResourceModel.Get<ISettingModel>();
        settings.InitContext<ViewerSettingContext>(null);
        var module = new ShutdownProbeModule();
        runtime.LoadModule(module);

        try
        {
            viewer.GetType().GetMethod("Start").Invoke(viewer, null);
            var canvas = Assert.IsType<TypeOEngine.Typedeaf.TK.Engine.Graphics.TKCanvas>(editor.MainCanvas);
            var shader = canvas.Shader.Handle;
            var textureShader = canvas.TextureShader.Handle;
            Assert.True(GL.IsProgram(shader));
            Assert.True(GL.IsProgram(textureShader));
            GL.UseProgram(0);

            viewer.GetType().GetMethod("Close").Invoke(viewer, null);

            Assert.False(GL.IsProgram(shader));
            Assert.False(GL.IsProgram(textureShader));
            Assert.Equal(1, module.CleanupCount);
            Assert.False(editor.Initialized);
        }
        finally
        {
            if (editor.Initialized)
            {
                runtime.Context.Exit();
                runtime.Context.Cleanup();
            }
            host.Context.Exit();
            if (host.Context.Game.Initialized)
                host.Context.Cleanup();
            settings.RemoveContext<ViewerSettingContext>();
        }
    }

    [Fact]
    public void Close_StopsAndCleansUpTheRuntimeOnce()
    {
        var (viewer, runtime) = CreateViewerWithRuntime();
        var module = new ShutdownProbeModule();
        runtime.LoadModule(module);
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();

        try
        {
            viewer.GetType().GetMethod("Close").Invoke(viewer, null);
            viewer.GetType().GetMethod("Close").Invoke(viewer, null);

            Assert.False(runtime.Context.Game.Initialized);
            Assert.False(module.Initialized);
            Assert.Equal(1, module.CleanupCount);
        }
        finally
        {
            runtime.Context.Exit();
            if (runtime.Context.Game.Initialized)
                runtime.Context.Cleanup();
        }
    }

    [Fact]
    public void Close_BeforeRuntimeStarts_DoesNotCleanUpUninitializedObjects()
    {
        var (viewer, runtime) = CreateViewerWithRuntime();
        var module = new ShutdownProbeModule();
        runtime.LoadModule(module);

        viewer.GetType().GetMethod("Close").Invoke(viewer, null);
        viewer.GetType().GetMethod("Close").Invoke(viewer, null);

        Assert.False(runtime.Context.Game.Initialized);
        Assert.Equal(0, module.CleanupCount);
    }

    [Fact]
    public void Close_CleansUpRuntimeWhenUnloadHookThrows()
    {
        var (viewer, runtime) = CreateViewerWithRuntime();
        var module = new ShutdownProbeModule();
        runtime.LoadModule(module);
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
        Action<ViewerUnloadedHook> fail = _ => throw new InvalidOperationException("Unload failed.");
        hooks.AddHook(fail);

        try
        {
            var error = Assert.Throws<TargetInvocationException>(() => viewer.GetType().GetMethod("Close").Invoke(viewer, null));
            Assert.IsType<InvalidOperationException>(error.InnerException);
            Assert.False(runtime.Context.Game.Initialized);
            Assert.Equal(1, module.CleanupCount);
        }
        finally
        {
            hooks.RemoveHook(fail);
            runtime.Context.Exit();
            if (runtime.Context.Game.Initialized)
                runtime.Context.Cleanup();
        }
    }

    private static (object Viewer, TypeO Runtime) CreateViewerWithRuntime(bool useEditorRuntime = false)
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var runtime = useEditorRuntime
            ? Utility.GetProperty<TypeO>(viewer, "EditorTypeO")
            : Utility.CreateTypeO(update: _ => { });
        if (!useEditorRuntime)
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
        return (viewer, runtime);
    }

    public class ShutdownProbeModule : Module<ModuleOption>
    {
        public int CleanupCount { get; private set; }
        protected override void Initialize() { }
        protected override void Cleanup() => CleanupCount++;
        protected override void LoadExtensions(TypeO typeO) { }
    }

    [Fact]
    public void ChildOfUnbuiltLogic_IsCreatedOnlyAfterItsParentIsAvailable()
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
        var creations = 0;
        Action<ViewerObjectCreateHook> create = hook =>
        {
            if (hook.RuntimeType != typeof(TestChildComponent)) return;
            var parent = Assert.IsType<TestLogic>(hook.Parent);
            var child = new TestChildComponent { Parent = parent };
            hook.Context.InitializeObject(child, parent, hook.Component.ID);
            hook.Result = child;
            creations++;
        };
        hooks.AddHook(create);
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var parent = MakeComponent(typeof(TestLogic), "");
            parent.Namespace = "Unbuilt";
            parent.ClassName = "NewLogic";
            parent.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            viewer.GetType().GetMethod("AddComponent").Invoke(viewer, new object[] { project, parent });
            var child = MakeComponent(typeof(TestChildComponent), "child", parent);

            hooks.Shoot(new ComponentAddedHook { Parent = parent, Child = child });
            Drain(viewer);

            Assert.Equal(0, creations);
            Assert.DoesNotContain(runtime.Context.ListAllTypeOObjects(), obj => obj is TestChildComponent);

            parent.Namespace = typeof(TestLogic).Namespace;
            parent.ClassName = typeof(TestLogic).Name;
            viewer.GetType().GetMethod("AddComponent").Invoke(viewer, new object[] { project, parent });
            Drain(viewer);

            var liveParent = runtime.Context.GetTypeOObjectByID<TestLogic>($"{scene.ID}/{parent.ID}");
            var liveChild = runtime.Context.GetTypeOObjectByID<TestChildComponent>($"{scene.ID}/{parent.ID}/child");
            Assert.Equal(1, creations);
            Assert.Same(liveParent, liveChild.Parent);
        }
        finally
        {
            hooks.RemoveHook(create);
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Theory]
    [InlineData("scene")]
    [InlineData("entity")]
    [InlineData("logic")]
    public void OrdinaryComponents_CanBeAddedRemovedAndRestored(string parentKind)
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
        Action<ViewerObjectCreateHook> create = hook =>
        {
            if (hook.RuntimeType != typeof(TestChildComponent)) return;
            var child = new TestChildComponent { Parent = hook.Parent };
            hook.Context.InitializeObject(child, hook.Parent, hook.Component.ID);
            hook.Result = child;
        };
        Action<ViewerObjectRemoveHook> remove = hook =>
        {
            if (hook.Object is not TestChildComponent) return;
            hook.Context.CleanupObject(hook.Object);
            hook.Handled = true;
        };
        hooks.AddHook(create);
        hooks.AddHook(remove);
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var parent = parentKind switch
            {
                "scene" => MakeComponent(typeof(TestScene), scene.ID),
                "entity" => MakeComponent(typeof(TestEntityWithData), "owner"),
                _ => MakeComponent(typeof(TestLogic), "owner")
            };
            if (parentKind == "entity") parent.BaseInheritedComponent = MakeComponent(typeof(Entity), "");
            if (parentKind == "logic") parent.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            var child = MakeComponent(typeof(TestChildComponent), "child", parent);
            viewer.GetType().GetMethod("AddComponent").Invoke(viewer,
                new object[] { project, parentKind == "scene" ? child : parent });
            Drain(viewer);

            var path = parentKind == "scene" ? $"{scene.ID}/child" : $"{scene.ID}/owner/child";
            var first = runtime.Context.GetTypeOObjectByID<TestChildComponent>(path);
            Assert.NotNull(first);
            child.Removed = true;
            hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = parent, Child = child });
            Drain(viewer);
            Assert.False(first.Initialized);
            child.Removed = false;
            hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = parent, Child = child });
            Drain(viewer);
            var restored = runtime.Context.GetTypeOObjectByID<TestChildComponent>(path);
            Assert.NotNull(restored);
            Assert.NotSame(first, restored);
        }
        finally
        {
            hooks.RemoveHook(create);
            hooks.RemoveHook(remove);
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Fact]
    public void LogicChildren_CanBeAddedRemovedAndRestoredInViewer()
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var owner = MakeComponent(typeof(TestLogic), "owner");
            owner.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            var nested = MakeComponent(typeof(TestLogic), "nested", owner);
            nested.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            viewer.GetType().GetMethod("AddComponent").Invoke(viewer, new object[] { project, owner });
            Drain(viewer);

            var parentObject = runtime.Context.GetTypeOObjectByID<TestLogic>($"{scene.ID}/owner");
            var childObject = runtime.Context.GetTypeOObjectByID<TestLogic>($"{scene.ID}/owner/nested");
            Assert.Same(parentObject, childObject.Parent);

            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
            nested.Removed = true;
            hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = owner, Child = nested });
            Drain(viewer);
            Assert.False(childObject.Initialized);
            Assert.Empty(parentObject.Logics.Get<TestLogic>());

            nested.Removed = false;
            hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = owner, Child = nested });
            Drain(viewer);
            var restored = Assert.Single(parentObject.Logics.Get<TestLogic>());
            Assert.NotSame(childObject, restored);
            Assert.True(restored.Initialized);
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Fact]
    public void AnimationPreview_UsesDisplayedRootAfterItsRuntimeIdIsAssigned()
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            typeof(Game).GetProperty(nameof(Game.ContentLoader)).SetValue(editorGame, runtime.Context.Game.ContentLoader);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var source = MakeComponent(typeof(TestPreviewAnimation), "");
            source.BaseInheritedComponent = MakeComponent(typeof(Entity), "");
            var child = MakeComponent(typeof(TestPreviewDrawable), "shape", source);
            child.BaseInheritedComponent = MakeComponent(typeof(Drawable), "");
            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
            hooks.Shoot(new AnimationPreviewHook
            {
                Project = project, Component = source, Frame = 3, Events = new[] { "Footstep" }
            });
            viewer.GetType().GetMethod("AddComponent").Invoke(viewer, new object[] { project, source });
            Assert.False(string.IsNullOrEmpty(source.ID));
            var animation = runtime.Context.GetTypeOObjectByID<TestPreviewAnimation>($"{scene.ID}/{source.ID}");
            var emitted = 0;
            using var subscription = animation.Events.GetOrCreateLocalSignal<TypeOEvent>("Footstep")
                .Subscribe(_ => emitted++);
            Drain(viewer);
            Assert.Equal(new[] { "Footstep" }, animation.PreviewEvents);
            Assert.Equal(1, emitted);
            Assert.Equal(3d, animation.Drawables.Get<TestPreviewDrawable>().Single().Amount);
            hooks.Shoot(new AnimationPreviewHook
            {
                Project = project, Component = source, Frame = 7, Events = new[] { "Footstep" }
            });
            Drain(viewer);
            Assert.Equal(2, emitted);
            Assert.Equal(7d, animation.Drawables.Get<TestPreviewDrawable>().Single().Amount);
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Fact]
    public void AnimationPreviewCapturesLiveValuesAndCopiesMutableValues()
    {
        _ = TypeDTKTestExtension.Initializer;
        var constructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}",
            constructor.GetParameters()[1].ParameterType);
        var project = (Project)constructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            typeof(Game).GetProperty(nameof(Game.ContentLoader)).SetValue(editorGame, runtime.Context.Game.ContentLoader);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var source = MakeComponent(typeof(TestPreviewAnimation), "animation");
            var child = MakeComponent(typeof(TestPreviewDrawable), "shape", source);
            child.Properties.Add(new Property { Name = nameof(TestPreviewDrawable.Amount), Type = typeof(double), Value = 100d });
            child.Properties.Add(new Property { Name = nameof(TestPreviewDrawable.Points), Type = typeof(List<int>), Value = new List<int>() });
            child.Properties.Add(new Property { Name = nameof(TestPreviewDrawable.Asset), Type = typeof(TestPreviewContent), Value = "base.png" });
            child.Properties.Add(new Property { Name = nameof(TestPreviewDrawable.Mode), Type = typeof(TestPreviewMode), Value = TestPreviewMode.First });
            child.Properties.Add(new Property { Name = nameof(Drawable.Hidden), Type = typeof(bool), Value = false });
            var animation = scene.Entities.Create<TestPreviewAnimation>("animation");
            var drawable = animation.Drawables.Create<TestPreviewDrawable>("shape");
            var asset = new TestPreviewContent();
            typeof(TypeOEngine.Typedeaf.Core.Engine.Contents.Content).GetProperty("FilePath")
                .SetValue(asset, Path.Combine(editorGame.ContentLoader.BasePath, "preview.png"));
            drawable.Asset = asset;
            animation.Clip.Layers.Add(new AnimationLayer
            {
                TargetId = "shape",
                Keyframes = new() { new AnimationKeyframe { Values = new()
                {
                    [nameof(TestPreviewDrawable.Amount)] = default,
                    [nameof(TestPreviewDrawable.Points)] = default,
                    [nameof(TestPreviewDrawable.Asset)] = default,
                    [nameof(TestPreviewDrawable.Mode)] = default
                } } }
            });
            animation.Clip.Validate();
            animation.Clip.Layers.Add(new AnimationLayer
            {
                Targets = new() { new() { TargetId = "shape", Properties = new() { "Amount" } } }
            });
            var capture = viewer.GetType().GetMethod("CapturePreviewValues", BindingFlags.Instance | BindingFlags.NonPublic);
            var targets = new[] { (Component: child, Id: child.ID, Path: child.FullParentPath + child.ID,
                Properties: child.Properties.Select(property => (property.Name, property.Type)).ToArray()) };
            animation.SetPreviewFrame(5);
            var result = (IReadOnlyDictionary<Component, IReadOnlyDictionary<string, object>>)capture.Invoke(viewer, new object[] { targets, animation });
            Assert.Equal(5d, result[child]["Amount"]);
            Assert.Equal("preview.png", result[child]["Asset"]);
            Assert.Equal(TestPreviewMode.Second, result[child]["Mode"]);
            Assert.Equal(new[] { 5 }, (List<int>)result[child]["Points"]);
            animation.SetPreviewFrame(10);
            Assert.Equal(new[] { 5 }, (List<int>)result[child]["Points"]);
            Assert.Equal(100d, child.Properties.Single(property => property.Name == "Amount").Value);
            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
            PropertyPreviewHook response = null;
            Action<PropertyPreviewHook> onPreview = hook => response = hook;
            hooks.AddHook(onPreview);
            try
            {
                var amount = child.Properties.Single(property => property.Name == "Amount");
                amount.Value = 42d;
                hooks.Shoot(new PropertyChangedHook { Component = child, Property = amount });
                Drain(viewer);
                Assert.Equal(42d, animation.BaseAmount);
                var requestId = Guid.NewGuid();
                hooks.Shoot(new AnimationPreviewHook { Project = project, Component = source, Frame = 7, RequestId = requestId });
                Drain(viewer);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.NotNull(response);
                Assert.Equal(requestId, response.RequestId);
                Assert.Equal(7d, response.Values[child]["Amount"]);
            }
            finally { hooks.RemoveHook(onPreview); }
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Fact]
    public void EntityDataChildren_LoadAndRespondToLiveEditsAndRemoval()
    {
        _ = TypeDTKTestExtension.Initializer;
        var projectConstructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}", projectConstructor.GetParameters()[1].ParameterType);
        var project = (Project)projectConstructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);
            var root = MakeComponent(typeof(TestEntityWithData), "owner");
            root.BaseInheritedComponent = MakeComponent(typeof(Entity), "");
            var built = MakeComponent(typeof(TestViewerData), "built", root);
            built.BaseInheritedComponent = MakeComponent(typeof(EntityData), "");
            var logic = MakeComponent(typeof(TestViewerDataLogic), "logic", root);
            logic.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            var added = MakeComponent(typeof(TestViewerAddedData), "added", root);
            added.BaseInheritedComponent = MakeComponent(typeof(EntityData), "");
            added.Properties.Add(new Property { Name = nameof(TestViewerData.Value), Type = typeof(int), Value = 23 });
            var removed = MakeComponent(typeof(TestViewerRemovedData), "removed", root);
            removed.BaseInheritedComponent = MakeComponent(typeof(EntityData), "");
            removed.Removed = true;

            viewer.GetType().GetMethod("AddComponent").Invoke(viewer, new object[] { project, root });
            Drain(viewer);

            var owner = runtime.Context.GetTypeOObjectByID<TestEntityWithData>($"{scene.ID}/owner");
            var builtData = runtime.Context.GetTypeOObjectByID<TestViewerData>($"{scene.ID}/owner/built");
            var addedData = runtime.Context.GetTypeOObjectByID<TestViewerAddedData>($"{scene.ID}/owner/added");
            Assert.Same(owner.BuiltData, builtData);
            Assert.Equal(23, addedData.Value);
            Assert.Same(addedData, owner.Logics.Get<TestViewerDataLogic>().Single().Data);
            Assert.Null(owner.GetData<TestViewerRemovedData>());

            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
            hooks.Shoot(new ComponentMovedHook { Parent = root, Child = built });
            Drain(viewer);
            Assert.Same(builtData, owner.GetData<TestViewerData>());
            Assert.Same(addedData, owner.GetData<TestViewerAddedData>());
            added.Properties.Last().Value = 47;
            hooks.Shoot(new PropertyChangedHook { Component = added, Property = added.Properties.Last() });
            Drain(viewer);
            Assert.Equal(47, addedData.Value);

            root.Children.Remove(added);
            hooks.Shoot(new ComponentRemovedHook { Parent = root, Child = added });
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(added, null);
            Drain(viewer);
            Assert.False(addedData.Initialized);
            Assert.Null(owner.GetData<TestViewerAddedData>());

            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(added, root);
            root.Children.Add(added);
            hooks.Shoot(new ComponentAddedHook { Parent = root, Child = added });
            Drain(viewer);
            var restored = owner.GetData<TestViewerAddedData>();
            Assert.NotNull(restored);
            Assert.NotSame(addedData, restored);
            Assert.Equal(47, restored.Value);
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Theory]
    [InlineData("entity", false, false)]
    [InlineData("entity", true, false)]
    [InlineData("scene", false, false)]
    [InlineData("scene", true, false)]
    [InlineData("stack", false, false)]
    [InlineData("stack", true, false)]
    [InlineData("entity", false, true)]
    [InlineData("entity", true, true)]
    [InlineData("scene", false, true)]
    [InlineData("scene", true, true)]
    public void RemovingNodesUpdatesViewer(string rootKind, bool inherited, bool logicChild)
    {
        _ = TypeDTKTestExtension.Initializer;
        var projectConstructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}", projectConstructor.GetParameters()[1].ParameterType);
        var project = (Project)projectConstructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);

            var sceneRoot = rootKind == "scene";
            var rootId = sceneRoot ? scene.ID : scene.ID + "-" + rootKind;
            var rootType = sceneRoot ? typeof(Scene) : rootKind == "entity" ? typeof(Entity) : typeof(DrawStack);
            var root = MakeComponent(rootType, rootId);
            var parent = rootKind == "entity" ? scene.Entities.Create<Entity>(rootId) : null;
            var stack = rootKind == "stack" ? scene.CreateDrawStack(rootId, rootId) : null;
            var child = MakeComponent(logicChild ? typeof(TestLogic) : typeof(Entity), "child", root);
            if (logicChild)
                child.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            var nested = logicChild ? null : MakeComponent(typeof(TestDrawable), "nested", child);
            if (nested != null)
                nested.BaseInheritedComponent = MakeComponent(typeof(Drawable), "");
            TypeOObject childObject = logicChild
                ? (parent?.Logics ?? scene.Logics).Create<TestLogic>(id: child.ID)
                : parent == null
                ? scene.Entities.Create<Entity>(child.ID, drawStack: stack)
                : parent.Entities.Create<Entity>(child.ID);
            var nestedObject = logicChild ? null : ((Entity)childObject).Drawables.Create<TestDrawable>(nested.ID);
            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();
            var removed = new List<Component>();
            Action<TypeOObjectRemovedFromViewHook> onRemoved = hook => removed.Add(hook.Component);
            hooks.AddHook(onRemoved);
            try
            {
                if (inherited)
                {
                    child.Removed = true;
                    hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = root, Child = child });
                }
                else
                {
                    root.Children.Remove(child);
                    hooks.Shoot(new ComponentRemovedHook { Parent = root, Child = child });
                    typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, null);
                }

                Drain(viewer);

                Assert.DoesNotContain(childObject, runtime.Context.ListAllTypeOObjects());
                if (nestedObject != null)
                    Assert.DoesNotContain(nestedObject, runtime.Context.ListAllTypeOObjects());
                if (logicChild)
                    Assert.Equal(1, ((TestLogic)childObject).CleanupCount);
                Assert.Equal(logicChild ? new[] { child } : new[] { nested, child }, removed);

                if (inherited)
                {
                    child.Removed = false;
                    hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = root, Child = child });
                }
                else
                {
                    typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, root);
                    root.Children.Add(child);
                    hooks.Shoot(new ComponentAddedHook { Parent = root, Child = child });
                }
                Drain(viewer);
                var prefix = sceneRoot ? scene.ID : scene.ID + "/" + rootId;
                if (logicChild)
                {
                    var restored = runtime.Context.GetTypeOObjectByID<TestLogic>(prefix + "/child");
                    Assert.NotNull(restored);
                    Assert.Same(parent ?? (TypeOObject)scene, restored.Parent);
                }
                else
                {
                    Assert.NotNull(runtime.Context.GetTypeOObjectByID<Entity>(prefix + "/child"));
                    Assert.NotNull(runtime.Context.GetTypeOObjectByID<TestDrawable>(prefix + "/child/nested"));
                }
            }

            finally
            {
                hooks.RemoveHook(onRemoved);
            }
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GameLogicChangesDoNotModifyViewerScene(bool inherited)
    {
        _ = TypeDTKTestExtension.Initializer;
        var projectConstructor = typeof(Project).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var dto = System.Text.Json.JsonSerializer.Deserialize("{\"ProjectName\":\"ViewerTest\",\"CSProjName\":\"ViewerTest\"}", projectConstructor.GetParameters()[1].ParameterType);
        var project = (Project)projectConstructor.Invoke(new[] { Path.GetTempPath(), dto });
        var tkViewer = new TKViewer { Project = project };
        tkViewer.Init();
        var viewer = Utility.GetProperty<object>(tkViewer, "Viewer");
        var editorGame = Utility.GetProperty<Game>(viewer, "Game");
        var runtime = Utility.CreateTypeO(update: _ => { });
        runtime.Context.Game.RunSynchronously = false;
        runtime.Start();
        try
        {
            var scene = runtime.Context.Game.Scenes.SetScene<TestScene>();
            typeof(Game).GetProperty(nameof(Game.Scenes)).SetValue(editorGame, runtime.Context.Game.Scenes);
            Utility.SetProperty(viewer, "EditorTypeO", runtime);

            var root = MakeComponent(typeof(Game), "game");
            var child = MakeComponent(typeof(TestLogic), "child", root);
            child.BaseInheritedComponent = MakeComponent(typeof(Logic), "");
            var gameLogic = runtime.Context.Game.Logics.Create<TestLogic>(id: child.ID);
            var sceneLogic = scene.Logics.Create<TestLogic>(id: child.ID);
            var hooks = ViewModelBase.ResourceModel.Get<IHookModel>();

            void AssertLogicsUnchanged()
            {
                var logics = runtime.Context.ListAllTypeOObjects().OfType<TestLogic>().Where(logic => logic.ID == child.ID).ToList();
                Assert.Equal(2, logics.Count);
                Assert.Contains(gameLogic, logics);
                Assert.Contains(sceneLogic, logics);
                Assert.Equal(0, gameLogic.CleanupCount);
                Assert.Equal(0, sceneLogic.CleanupCount);
            }

            if (inherited)
            {
                child.Removed = true;
                hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = root, Child = child });
            }
            else
            {
                root.Children.Remove(child);
                hooks.Shoot(new ComponentRemovedHook { Parent = root, Child = child });
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, null);
            }
            Drain(viewer);
            AssertLogicsUnchanged();

            if (inherited)
            {
                child.Removed = false;
                hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = root, Child = child });
            }
            else
            {
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, root);
                root.Children.Add(child);
                hooks.Shoot(new ComponentAddedHook { Parent = root, Child = child });
            }
            Drain(viewer);
            AssertLogicsUnchanged();
        }
        finally
        {
            foreach (var removeHook in Utility.GetProperty<List<Action>>(viewer, "RemoveHooks"))
                removeHook();
            runtime.Context.Game.Exit();
        }
    }

    private static Component MakeComponent(Type type, string id, Component parent = null)
    {
        var component = new Component { Namespace = type.Namespace, ClassName = type.Name };
        component.Properties.Add(new Property { Name = "ID", Value = id });
        if (parent != null)
        {
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(component, parent);
            parent.Children.Add(component);
        }
        return component;
    }

    private static void Drain(object viewer)
    {
        var queue = Utility.GetProperty<ConcurrentQueue<Action>>(viewer, "PendingHookOperations");
        while (queue.TryDequeue(out var operation))
            operation();
    }

    public class TestScene : Scene
    {
        public override void Update(double dt) { }
        public override void Draw() { }
        public override void OnEnter(Scene from) { }
        public override void OnExit(Scene to) { }
        protected override void Cleanup() { }
    }
}

public class TestDrawable : Drawable
{
    protected override void Initialize() { }
    protected override void Cleanup() { }
    public override void Draw(ICanvas canvas) { }
}

public class TestPreviewDrawable : TestDrawable
{
    public double Amount { get; set; }
    public List<int> Points { get; set; } = new();
    public TestPreviewContent Asset { get; set; }
    public TestPreviewMode Mode { get; set; } = TestPreviewMode.Second;
}

public enum TestPreviewMode { First, Second }

public class TestPreviewContent : TypeOEngine.Typedeaf.Core.Engine.Contents.Content
{
    protected override void Load(string path) { }
    protected override void Cleanup() { }
}

public class TestPreviewAnimation : Entity, IAnimationPlayer
{
    public AnimationClip Clip { get; set; } = new();
    public List<string> PreviewEvents { get; } = new();
    public double BaseAmount { get; private set; }
    public void PrepareAnimation() { }
    public void EmitPreviewEvents(IReadOnlyList<string> names)
    {
        PreviewEvents.AddRange(names);
        foreach (var name in names) Events.GetOrCreateLocalSignal<TypeOEvent>(name).Emit(new TypeOEvent());
    }
    public void SetPreviewBaseValue(TypeOEngine.Typedeaf.Core.Engine.TypeOObject child, string propertyName, object value)
    {
        if (propertyName == nameof(TestPreviewDrawable.Amount)) BaseAmount = (double)value;
    }
    public void SetPreviewFrame(int? frame)
    {
        if (!frame.HasValue) return;
        var drawable = Drawables.Get<TestPreviewDrawable>().Single();
        drawable.Amount = frame.Value;
        drawable.Points.Clear();
        drawable.Points.Add(frame.Value);
    }
}

public class TestLogic : Logic
{
    public int CleanupCount { get; private set; }
    protected override void Initialize() { }
    protected override void Cleanup() => CleanupCount++;
    public override void Update(double dt) { }
}

public class TestChildComponent : TypeOObject, IHasParent
{
    public TypeOObject Parent { get; set; }
    protected override void Initialize() { }
    protected override void Cleanup() { }
}

public class TestEntityWithData : Entity
{
    public TestViewerData BuiltData { get; private set; }
    protected override void Initialize()
    {
        base.Initialize();
        BuiltData = CreateData<TestViewerData>("built");
    }
}

public class TestViewerData : EntityData
{
    public int Value { get; set; }
    protected override void Initialize() { }
}

public class TestViewerAddedData : TestViewerData { }
public class TestViewerRemovedData : TestViewerData { }

public class TestViewerDataLogic : Logic
{
    [TypeOInject]
    public TestViewerAddedData Data { get; private set; }
    protected override void Initialize() { }
    protected override void Cleanup() { }
    public override void Update(double dt) { }
}
