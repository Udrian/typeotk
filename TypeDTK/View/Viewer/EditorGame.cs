using TypeOEngine.Typedeaf.Core.Common;
using TypeD.View.Viewer;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.TK.Engine.Graphics;

namespace TypeDTK.View.Viewer
{
    internal class EditorGame : Game
    {
        [TypeOInject]
        private Context Context { get; set; }

        public Vec2i InitSize { get; set; }
        public string ShaderBasePath { get; set; }
        public FakeWindow Window { get; set; }
        public ICanvas Canvas { get; set; }
        /// <summary>The editor camera, applied right before drawing so it wins over cameras moved by game logic.</summary>
        public ViewerCamera EditorCamera { get; set; }

        protected override void Initialize()
        {
            base.Initialize();
            MainWindow = Window = new FakeWindow()
            {
                Size = InitSize
            };

            var canvas = new TKCanvas(Window, new Rectangle(new Vec2(), Window.Size), null, ShaderBasePath);
            Context.InitializeObject(canvas);
            Window.Canvas = Canvas = canvas;
            Scenes.SetScene<EditorScene>();
        }

        protected override void Cleanup()
        {
            base.Cleanup();
        }

        public override void Draw()
        {
            if (Canvas == null) return;
            if (EditorCamera != null)
            {
                Canvas.WorldTranslation = new Vec3(EditorCamera.X, EditorCamera.Y, 0);
                Canvas.WorldScale = EditorCamera.Zoom;
            }
            Scenes.Draw();
        }

        private ISimulationModel SimulationModel { get; } = ViewModelBase.ResourceModel?.Get<ISimulationModel>();

        public override void Update(double dt)
        {
            var simulationDt = SimulationModel == null ? dt : SimulationModel.ResolveDeltaTime(dt);
            if (simulationDt == null)
            {
                // Paused: still let removed nodes leave the scene, but run no game logic
                Scenes?.CurrentScene?.Entities.ProcessRemovals();
                return;
            }

            Scenes?.Update(simulationDt.Value);
        }
    }
}
