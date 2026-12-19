using System.Collections.Concurrent;
using System.Reflection;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Models.Data.Hooks;
using TypeDTK.View.Viewer;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOTKTest.TypeTest;

namespace TypeDTKTest;

public class ViewerRemovalTests
{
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

public class TestLogic : Logic
{
    public int CleanupCount { get; private set; }
    protected override void Initialize() { }
    protected override void Cleanup() => CleanupCount++;
    public override void Update(double dt) { }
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
