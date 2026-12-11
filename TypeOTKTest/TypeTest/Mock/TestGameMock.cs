using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOTKTest.TypeTest.Mock
{
    internal class TestGameMock : Game
    {
        [TypeOInject]
        private Context Context { get; set; }

        internal Action<Context> InitializeAction { get; set; }
        internal Action<Context> UpdateAction { get; set; }
        internal Action<Context> DrawAction { get; set; }
        internal Action<Context> CleanUpAction { get; set; }

        public static string GameName { get; set; } = "test";
        protected override void Initialize() { base.Initialize(); InitializeAction?.Invoke(Context); }
        protected override void Cleanup() { CleanUpAction?.Invoke(Context); }
        public override void Update(double dt) { if (UpdateAction == null) Exit(); else UpdateAction.Invoke(Context); }
        public override void Draw() { DrawAction?.Invoke(Context); }
    }
}
