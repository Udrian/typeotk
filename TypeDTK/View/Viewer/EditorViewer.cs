using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Threading;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.View.Viewer;
using TypeD.ViewModel;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.Components;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares.Interfaces;
using TypeOEngine.Typedeaf.Desktop.Engine.Hardwares;
using TypeOEngine.Typedeaf.TK.Engine.Graphics;
using EngineContent = TypeOEngine.Typedeaf.Core.Engine.Contents.Content;
using Module = TypeOEngine.Typedeaf.Core.Engine.Module;

namespace TypeDTK.View.Viewer
{
    internal class EditorViewer
    {
        private TypeO EditorTypeO { get; set; }
        private EditorGame Game { get; set; }
        private Project Project { get; set; }

        private IHookModel HookModel { get; set; }
        // Editor hooks are shot on the UI thread, but the view can only be changed while the GL context is
        // current, so every handler is queued and run from UpdateAndDraw inside the render pass.
        private ConcurrentQueue<Action> PendingHookOperations { get; } = new();
        private List<Action> RemoveHooks { get; } = new();
        private HashSet<string> MissingPreviewSignals { get; } = new(StringComparer.Ordinal);
        private Component DisplayedComponent { get; set; }
        private TypeOObject DisplayedObject { get; set; }
        private bool Closed { get; set; }

        public EditorViewer(Project project, List<Tuple<Module, ModuleOption>> modules)
        {
            this.Project = project;
            HookModel = ViewModelBase.ResourceModel.Get<IHookModel>();

            // A fresh run of the project starts with an empty game log
            ViewModelBase.ResourceModel.Get<IGameLogModel>()?.Clear();

            EditorTypeO = (TypeO)TypeO.Create<EditorGame>("Drawable Viewer")
                .SetLogger<EditorGameLogger>(new DefaultLoggerOption() { LogLevel = LogLevel.Debug });
            Game = (EditorGame)EditorTypeO.Context.Game;
            Game.RunSynchronously = false;
            Game.ShaderBasePath = project.ProjectBuildOutputPath;

            foreach (var module in modules)
            {
                EditorTypeO.LoadModule(module.Item1, module.Item2);
            }

            AddDeferredHook<ViewerClearColorChangedHook>((hook) =>
            {
                if (Game.Scenes.CurrentScene is EditorScene scene)
                    scene.ClearColor = hook.Color;
            });

            AddDeferredHook<PropertyChangedHook>((hook) =>
            {
                var id = GetViewPath(hook.Component.FullParentPath + hook.Component.ID);
                TypeOObject obj = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(id);
                if (obj == null) // The view may have been cleared or reloaded before this deferred change runs
                    return;
                var objType = obj.GetType();
                var value = hook.Property.Value;
                var definition = ViewModelBase.ResourceModel.Get<IPropertyModel>().Get(hook.Property.Type);
                if (definition != null && definition.ValueType != definition.Type)
                    return;
                objType.GetProperty(hook.Property.Name)?.SetValue(obj, value);
                UpdateAnimationBaseValue(obj, hook.Property.Name, value);
            });
            AddHook<AnimationPreviewHook>(hook =>
            {
                if (!ReferenceEquals(hook.Project, Project)) return;
                var path = hook.Component.FullParentPath + hook.Component.ID;
                var targets = hook.Frame.HasValue
                    ? hook.Component.Children.Where(child => !child.Removed)
                        .Select(child => (Component: child, Id: child.ID, Path: child.FullParentPath + child.ID,
                            Properties: child.Properties.Select(property => (property.Name, property.Type)).ToArray()))
                        .ToArray()
                    : null;
                PendingHookOperations.Enqueue(() =>
                {
                    var id = GetViewPath(path);
                    var target = ReferenceEquals(hook.Component, DisplayedComponent)
                        ? DisplayedObject : EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(id);
                    if (target is IAnimationPlayer animation)
                    {
                        animation.SetPreviewFrame(hook.Frame);
                        if (hook.Events is { Count: > 0 })
                        {
                            var available = EventSignal.GetDefinitions(animation.GetType())
                                .Where(signal => signal.EventType == typeof(TypeOEvent))
                                .Select(signal => signal.Name).ToHashSet(StringComparer.Ordinal);
                            var declared = hook.Component.EventGraph.Emitters.Select(port => port.Name).ToHashSet(StringComparer.Ordinal);
                            foreach (var missing in hook.Events.Where(name => declared.Contains(name) && !available.Contains(name)).Distinct())
                                if (MissingPreviewSignals.Add(animation.GetType().FullName + "." + missing))
                                    ViewModelBase.ResourceModel.Get<ILogModel>().Log(
                                        $"Animation preview event '{missing}' is unavailable. Build and reload the project to preview it.");
                            animation.EmitPreviewEvents(hook.Events);
                        }
                        if (hook.Frame.HasValue)
                        {
                            var values = CapturePreviewValues(targets, animation);
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (!Closed)
                                    HookModel.Shoot(new PropertyPreviewHook
                                    {
                                        Project = Project, Source = hook.Component, RequestId = hook.RequestId,
                                        Active = true, Values = values
                                    });
                            });
                        }
                    }
                });
            });
            AddDeferredHook<ContentLoadRequestedHook>((hook) =>
            {
                ProcessContentLoad(hook);
            });
            AddDeferredHook<ComponentAddedHook>((hook) =>
            {
                if (hook.Child.ParentComponent != hook.Parent || !hook.Parent.Children.Contains(hook.Child))
                    return;
                AddComponentToView(project, hook.Child, hook.Parent);
            });
            AddDeferredHook<ComponentMovedHook>((hook) =>
            {
                if (hook.Child.IsBasedOn(typeof(EntityData)))
                    return;
                // Objects are appended on creation, so re-create the moved node and every later sibling to keep the order.
                var siblings = hook.Parent.Children.ToList();
                var start = siblings.IndexOf(hook.Child);
                if (start < 0) return;
                var affected = siblings.Skip(start).Where(c => !c.Removed && !c.IsBasedOn(typeof(EntityData))).ToList();
                foreach (var sibling in affected)
                    RemoveComponentObjects(project, sibling);
                foreach (var sibling in affected)
                    AddComponentToView(project, sibling, hook.Parent);
            });
            AddHook<ComponentRemovedHook>((hook) =>
            {
                var path = hook.Child.FullParentPath + hook.Child.ID;
                PendingHookOperations.Enqueue(() => RemoveComponentObjects(project, hook.Child, path));
            });
            AddDeferredHook<ComponentRemovedStateChangedHook>((hook) =>
            {
                if (hook.Child.Removed)
                {
                    RemoveComponentObjects(project, hook.Child);
                }

                else
                {
                    var parentObj = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(GetViewPath(hook.Parent.FullParentPath + hook.Parent.ID));
                    if (parentObj is Entity || parentObj is Scene || parentObj is DrawStack || parentObj is Logic)
                        AddComponentToView(project, hook.Child, hook.Parent);
                }
            });
        }

        private IReadOnlyDictionary<Component, IReadOnlyDictionary<string, object>> CapturePreviewValues(
            (Component Component, string Id, string Path, (string Name, Type Type)[] Properties)[] targets,
            IAnimationPlayer animation)
        {
            var result = new Dictionary<Component, IReadOnlyDictionary<string, object>>();
            foreach (var group in animation.Clip.Layers.SelectMany(layer => layer.Targets)
                .GroupBy(target => target.TargetId, StringComparer.Ordinal))
            {
                var descriptor = targets.FirstOrDefault(child => child.Id == group.Key);
                if (descriptor.Component == null) continue;
                var id = GetViewPath(descriptor.Path);
                var target = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(id);
                if (target == null) continue;
                var names = group.SelectMany(target => target.Properties).ToHashSet(StringComparer.Ordinal);
                var values = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var property in descriptor.Properties.Where(property => names.Contains(property.Name)))
                {
                    var reflected = target.GetType().GetProperty(property.Name);
                    if (reflected?.CanRead != true || reflected.GetIndexParameters().Length != 0) continue;
                    var value = reflected.GetValue(target);
                    if (typeof(EngineContent).IsAssignableFrom(property.Type))
                        value = value is EngineContent content ? Path.GetRelativePath(Game.ContentLoader.BasePath, content.FilePath) : null;
                    else if (value != null)
                    {
                        var json = JsonSerializer.SerializeToElement(value, property.Type, AnimationClip.SerializationOptions);
                        value = json.Deserialize(property.Type, AnimationClip.SerializationOptions);
                    }
                    values.Add(property.Name, value);
                }
                result.Add(descriptor.Component, values);
            }
            return result;
        }

        public void Start()
        {
            if(!EditorTypeO.Context.Game.Initialized)
                EditorTypeO.Start();
        }

        public void Clear()
        {
            if (Game == null) return;
            DisplayedComponent = null;
            DisplayedObject = null;
            HookModel.Shoot(new ViewerClearingHook { Context = EditorTypeO.Context });
            Game.Scenes.CurrentScene.Entities.Clear();
            Game.Scenes.CurrentScene.Entities.Update(0);
            Game.Scenes.CurrentScene.Drawables.Clear();
            Game.Scenes.CurrentScene.Logics.Destroy<Logic>();
            if(!(Game.Scenes.CurrentScene is EditorScene))
            {
                Game.Scenes.ClearScenes();
                Game.Scenes.SetScene<EditorScene>();
            }
            HookModel.Shoot(new ViewerUnloadedHook { Project = Project });
        }

        public void AddComponent(Project project, Component component)
        {
            var addedTypeOObject = InternalAddComponent(project, component);
            if (addedTypeOObject == null)
                return;

            component.ID = addedTypeOObject.ID;
            DisplayedComponent = component;
            DisplayedObject = addedTypeOObject;
            if (component.FullName != addedTypeOObject.GetType().FullName)
                throw new Exception($"Component type '{component.FullName}' does not match the type of the created object '{addedTypeOObject.GetType().FullName}'.");
            HookModel.Shoot(new TypeOObjectAddedToViewHook() { Context = EditorTypeO.Context, TypeOObject = addedTypeOObject, Component = component });

            var childComponents = component.Children.OrderBy(DataFirst).Flatten(c => c.Children.OrderBy(DataFirst)).ToList();
            foreach (var childComponent in childComponents)
            {
                if (childComponent.Removed || childComponent.Template is IGameServiceTemplate or LogicStateComponentTemplate || HasRemovedParent(childComponent, component))
                    continue;
                var id = GetViewPath(childComponent.FullParentPath + childComponent.ID);

                var childTypeOObject = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(id);
                var createdLive = false;
                if (childTypeOObject == null && !childComponent.Removed)
                {
                    // Component added in the editor but not yet part of the built (saved) game code
                    childTypeOObject = InternalAddComponent(project, childComponent, childComponent.ParentComponent);
                    if (childTypeOObject != null)
                    {
                        childComponent.ID = childTypeOObject.ID;
                        createdLive = true;
                    }
                }
                if(childTypeOObject == null)
                    throw new Exception($"Could not find the TypeO object for component '{childComponent.FullParentPath}{childComponent.ID}'");

                if (childComponent.FullName != childTypeOObject.GetType().FullName)
                    throw new Exception($"Component type '{childComponent.FullName}' does not match the type of the created object '{childTypeOObject.GetType().FullName}'.");
                HookModel.Shoot(new TypeOObjectAddedToViewHook() { Context = EditorTypeO.Context, TypeOObject = childTypeOObject, Component = childComponent });
                if (createdLive)
                {
                    foreach (var property in childComponent.Properties.Where(p => p.Name != "ID" && !p.ReadOnly && childComponent.HasPropertyOverridesFor(p.Name)).ToList())
                        HookModel.Shoot(new PropertyChangedHook() { Component = childComponent, Property = property });
                }
            }
        }

        private static bool HasRemovedParent(Component child, Component root)
        {
            for (var parent = child.ParentComponent; parent != null && parent != root; parent = parent.ParentComponent)
                if (parent.Removed)
                    return true;
            return false;
        }

        private static int DataFirst(Component component) => component.IsBasedOn(typeof(EntityData)) ? 0 : 1;

        private void SyncContentBasePath()
        {
            if (Game?.ContentLoader != null)
                Game.ContentLoader.BasePath = Project.ProjectContentPath;
        }

        private Type ResolveType(Project project, string fullName)
        {
            var type = project.Assembly?.GetType(fullName);
            if (type != null)
                return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic)
                    continue;
                try
                {
                    type = assembly.GetType(fullName);
                }
                catch (Exception)
                {
                    continue;
                }
                if (type != null)
                    return type;
            }
            return null;
        }

        private TypeOObject InternalAddComponent(Project project, Component component, Component parent = null)
        {
            SyncContentBasePath();
            var typeInfo = ResolveType(project, component.FullName);
            if (typeInfo == null) return null;

            var liveParent = parent == null ? Game.Scenes.CurrentScene
                : EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(GetViewPath(parent.FullParentPath + parent.ID));
            if (parent != null && liveParent == null)
                return null;

            var custom = HookModel.Shoot(new ViewerObjectCreateHook
            {
                Context = EditorTypeO.Context, Component = component, RuntimeType = typeInfo, Parent = liveParent
            });
            if (custom.Result != null) return custom.Result;

            if (parent != null)
            {
                var parentObject = liveParent;
                if (component.IsBasedOn(typeof(Logic)))
                {
                    if (parentObject is Entity logicEntity)
                        return logicEntity.Logics.Create(typeInfo, component.ID);
                    if (parentObject is Scene logicScene)
                        return logicScene.Logics.Create(typeInfo, component.ID);
                    if (parentObject is Game logicGame)
                        return logicGame.Logics.Create(typeInfo, component.ID);
                    if (parentObject is Logic parentLogic)
                        return parentLogic.Logics.Create(typeInfo, component.ID);
                    throw new InvalidOperationException("Logic components require an Entity, Scene, Game, or Logic parent.");
                }
                if (parentObject is DrawStack parentStack)
                {
                    if (component.IsBasedOn(typeof(Drawable)))
                        return parentStack.DrawableManager.Create(typeInfo, component.ID);
                    if (component.IsBasedOn(typeof(Entity)))
                        return Game.Scenes.CurrentScene.Entities.Create(typeInfo, component.ID, drawStack: parentStack);
                }
                else if (parentObject is Entity parentEntity)
                {
                    if (component.IsBasedOn(typeof(EntityData)))
                        return parentEntity.CreateData(typeInfo, component.ID);
                    if (component.IsBasedOn(typeof(Drawable)))
                        return parentEntity.Drawables.Create(typeInfo, component.ID);
                    if (component.IsBasedOn(typeof(Entity)))
                        return parentEntity.Entities.Create(typeInfo, component.ID);
                }
            }
            if (component.IsBasedOn(typeof(DrawStack)))
            {
                return Game.Scenes.CurrentScene.CreateDrawStack(component.ID, component.Name);
            }
            if (component.IsBasedOn(typeof(Logic)))
            {
                return Game.Scenes.CurrentScene.Logics.Create(typeInfo, component.ID);
            }
            if (component.IsBasedOn(typeof(Drawable)))
            {
                return Game.Scenes.CurrentScene.Drawables.Create(typeInfo, component.ID);
            }
            else if (component.IsBasedOn(typeof(Entity)))
            {
                return Game.Scenes.CurrentScene.Entities.Create(typeInfo, component.ID);
            }
            else if (component.IsBasedOn(typeof(Scene)))
            {
                Game.Scenes.ClearScenes();
                return Game.Scenes.SetScene(typeInfo);
            }
            return null;
        }

        private void AddComponentToView(Project project, Component child, Component parent)
        {
            if (parent.IsBasedOn(typeof(Game)) || child.Template is IGameServiceTemplate or LogicStateComponentTemplate) return;
            var addedObject = InternalAddComponent(project, child, parent);
            if (addedObject == null)
                return;

            child.ID = addedObject.ID;
            SyncAddedComponent(project, child, addedObject);
        }

        private void SyncAddedComponent(Project project, Component component, TypeOObject obj)
        {
            if (component.Removed)
            {
                RemoveComponentObjects(project, component);
                return;
            }
            HookModel.Shoot(new TypeOObjectAddedToViewHook() { Context = EditorTypeO.Context, TypeOObject = obj, Component = component });
            foreach (var property in component.Properties.Where(p => p.Name != "ID" && !p.ReadOnly && component.HasPropertyOverridesFor(p.Name)).ToList())
                HookModel.Shoot(new PropertyChangedHook() { Component = component, Property = property });
            foreach (var child in component.Children.OrderBy(DataFirst))
            {
                if (child.Template is IGameServiceTemplate or LogicStateComponentTemplate)
                    continue;
                var nested = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(GetViewPath(child.FullParentPath + child.ID));
                if (nested == null && !child.Removed)
                    nested = InternalAddComponent(project, child, component);
                if (nested != null)
                    SyncAddedComponent(project, child, nested);
            }
            if (obj is IAnimationPlayer animation)
                PendingHookOperations.Enqueue(animation.PrepareAnimation);
        }

        private void RemoveComponentObjects(Project project, Component component, string path = null)
        {
            path ??= component.FullParentPath + component.ID;
            foreach (var child in component.Children.ToList())
                RemoveComponentObjects(project, child, path + "/" + child.ID);

            var obj = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(GetViewPath(path));
            if (obj == null)
                return;

            HookModel.Shoot(new TypeOObjectRemovedFromViewHook() { Context = EditorTypeO.Context, TypeOObject = obj, Component = component });
            InternalRemoveComponent(project, obj);
        }

        private string GetViewPath(string path)
        {
            var sceneId = Game.Scenes.CurrentScene.ID;
            return path == sceneId || path.StartsWith(sceneId + "/", StringComparison.Ordinal)
                ? path
                : sceneId + "/" + path;
        }

        private void InternalRemoveComponent(Project project, TypeOObject obj)
        {
            if (HookModel.Shoot(new ViewerObjectRemoveHook { Context = EditorTypeO.Context, Object = obj }).Handled)
                return;
            if (obj is DrawStack drawStack)
            {
                Game.Scenes.CurrentScene.RemoveDrawStack(drawStack.ID);
            }
            else if (obj is Entity entity)
            {
                entity.Remove();
                if(entity.Parent is IHasEntities parentWithEntities)
                    parentWithEntities.Entities.ProcessRemovals();
                else
                    Game.Scenes.CurrentScene.Entities.ProcessRemovals();
            }
            else if (obj is EntityData data && data.Parent is Entity owner)
            {
                owner.DestroyData(data);
            }
            else if (obj is Drawable drawable)
            {
                if (drawable.Parent is DrawStack ownerStack)
                    ownerStack.DrawableManager.Destroy(drawable);
                else if(drawable.Parent is IHasEntities parentWithEntities)
                    parentWithEntities.Drawables.Destroy(drawable);
                else
                    Game.Scenes.CurrentScene.Drawables.Destroy(drawable);
            }
            else if (obj is Logic logic)
            {
                (logic.LogicManager ?? throw new InvalidOperationException("The logic has no owning manager.")).Destroy(logic);
            }
            else if (obj is Scene scene)
            {
                Game.Scenes.SetScene(null);
            }
        }

        public void SetWindowSize(Vec2i size)
        {
            if (Game == null) return;
            if (Game.Window == null)
            {
                Game.InitSize = size;
            }
            else
            {
                Game.Window.Size = new Vec2i(size);
                if(Game.Canvas != null)
                {
                    Game.Canvas.Viewport = new Rectangle(Game.Canvas.Viewport.Pos, size);
                    // Keeps one world unit per viewer unit, the editor camera maps the pointer with that
                    (Game.Canvas as TKCanvas)?.UpdateProjection();
                }
            }
        }

        public void SetCamera(ViewerCamera camera)
        {
            if (Game != null)
                Game.EditorCamera = camera;
        }

        public void UpdateAndDraw(MouseStateSnapshot mouseState, IEnumerable<KeyboardKey> keys)
        {
            if (EditorTypeO.Context.Game.Initialized)
            {
                var hardwares = EditorTypeO.Context.Hardwares;
                (hardwares[typeof(IMouseHardware)] as IMouseHardware)?.SetState(mouseState);
                (hardwares[typeof(IKeyboardHardware)] as ViewerKeyboardHardware)?.SetState(keys);
                while (PendingHookOperations.TryDequeue(out var operation))
                {
                    operation();
                }
                EditorTypeO.Context.ProcessGame();
            }
        }

        private void ProcessContentLoad(ContentLoadRequestedHook request)
        {
            var id = GetViewPath(request.Component.FullParentPath + request.Component.ID);

            var obj = EditorTypeO.Context.GetTypeOObjectByID<TypeOObject>(id);
            var property = obj?.GetType().GetProperty(request.Property.Name);
            if (property == null)
                return;

            if (request.Association == null)
            {
                property.SetValue(obj, null);
                UpdateAnimationBaseValue(obj, request.Property.Name, null);
                return;
            }

            SyncContentBasePath();
            var load = typeof(ContentLoader)
                .GetMethod(nameof(ContentLoader.LoadContent), new[] { typeof(string) })
                .MakeGenericMethod(request.Association.EngineImplementationType);
            var content = load.Invoke(Game.ContentLoader, new object[] { request.Path });
            property.SetValue(obj, content);
            UpdateAnimationBaseValue(obj, request.Property.Name, content);
            request.Loaded?.Invoke(content);
        }

        private static void UpdateAnimationBaseValue(TypeOObject child, string propertyName, object value)
        {
            if (child is IHasParent parent && parent.Parent is IAnimationPlayer animation)
                animation.SetPreviewBaseValue(child, propertyName, value);
        }

        public void Close()
        {
            if (Closed) return;
            Closed = true;

            // The viewer is recreated when the game is reloaded, so the old game must stop receiving editor changes
            foreach (var removeHook in RemoveHooks)
                removeHook();
            RemoveHooks.Clear();
            PendingHookOperations.Clear();

            try
            {
                HookModel.Shoot(new ViewerUnloadedHook { Project = Project });
            }
            finally
            {
                EditorTypeO.Context.Exit();
                if (EditorTypeO.Context.Game.Initialized)
                    EditorTypeO.Context.Cleanup();
            }
        }

        private void AddHook<T>(Action<T> action) where T : Hook, new()
        {
            HookModel.AddHook(action);
            RemoveHooks.Add(() => HookModel.RemoveHook(action));
        }

        // Defers the handler to the next render pass, where the viewer's GL context is current
        private void AddDeferredHook<T>(Action<T> action) where T : Hook, new()
        {
            AddHook<T>((hook) => PendingHookOperations.Enqueue(() => action(hook)));
        }
    }
}