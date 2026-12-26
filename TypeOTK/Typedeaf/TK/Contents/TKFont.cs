using TypeOEngine.Typedeaf.Core.Attributes;
using FontStashSharp;
using OpenTK.Graphics.OpenGL4;
using Matrix4 = OpenTK.Mathematics.Matrix4;
using System.Numerics;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.TK.Engine.Graphics;
using TypeOTK.Typedeaf.TK.Engine.Graphics;
using Color = TypeOEngine.Typedeaf.Core.Common.Color;

namespace TypeOEngine.Typedeaf.TK
{
    namespace Contents
    {
        /// <summary>
        /// OpenTK implementation of Font
        /// </summary>
        public class TKFont : Font
        {
            [TypeOInject]
            private ILogger Logger { get; set; }
            private FontSystem FontSystem { get; set; }
            private SpriteFontBase SpriteFont { get; set; }
            private TKFontRenderer Renderer { get; set; }

            /// <inheritdoc/>
            public override int FontSize
            {
                get => base.FontSize;
                set
                {
                    if (base.FontSize != value)
                    {
                        base.FontSize = value;
                        Load(FilePath);
                    }
                }
            }

            /// <inheritdoc/>
            protected override void Load(string path)
            {
                OwningContext.InvokeOnMainThread(() => LoadOnMainThread(path));
            }

            private void LoadOnMainThread(string path)
            {
                Release();

                // Obsolete setting kept to preserve the current glyph rendering behavior.
#pragma warning disable CS0618
                var fontSystem = new FontSystem(new FontSystemSettings { PremultiplyAlpha = false });
#pragma warning restore CS0618
                fontSystem.AddFont(File.ReadAllBytes(path));

                FontSystem = fontSystem;
                Renderer = new TKFontRenderer();
                SpriteFont = fontSystem.GetFont(Math.Max(FontSize, 1));

                TKGLHelper.CheckGLError($"Error loading Font '{FilePath}'");
            }

            /// <inheritdoc/>
            protected override void Cleanup()
            {
                OwningContext.InvokeOnMainThread(Release);
            }

            private void Release()
            {
                SpriteFont = null;
                FontSystem?.Dispose();
                FontSystem = null;
                Renderer?.Dispose();
                Renderer = null;
            }

            /// <inheritdoc/>
            public override Vec2 MeasureString(string text)
            {
                var size = SpriteFont.MeasureString(text);
                return new Vec2(size.X, size.Y);
            }

            /// <summary>
            /// Draws the text with its top left corner at the position, where the position origin is the bottom left of the viewport
            /// </summary>
            /// <param name="text">Text to draw</param>
            /// <param name="position">Top left position of the text</param>
            /// <param name="scale">The scaling amount</param>
            /// <param name="color">Color of the text</param>
            /// <param name="flipped">How the text should be flipped</param>
            /// <param name="rotation">Rotation angle in degrees.</param>
            /// <param name="origin">Local text offset used as the rotation pivot.</param>
            /// <param name="clipRect">Optional local rectangle to clip the text to.</param>
            public void Draw(string text, Vec2 position, Vec2 scale, Color color, Flipped flipped = Flipped.None, double rotation = 0, Vec2? origin = null, Rectangle? clipRect = null)
            {
                var rotationOrigin = origin ?? Vec2.Zero;
                Renderer.Begin(
                    (float)position.X,
                    (float)position.Y,
                    flipped,
                    rotation,
                    (float)(position.X + rotationOrigin.X),
                    (float)(position.Y - rotationOrigin.Y),
                    clipRect
                );
                SpriteFont.DrawText(Renderer, text, System.Numerics.Vector2.Zero, new FSColor(color.R, color.G, color.B, color.A), scale: new Vector2((float)scale.X, (float)scale.Y));
                Renderer.End();

                var error = GL.GetError();
                if (error != ErrorCode.NoError && error != ErrorCode.InvalidEnum)
                {
                    Logger.Log(LogLevel.Error, $"Error drawing Font '{FilePath}' with the error: '{error.ToString()}'");
                }
            }

            /// <summary>
            /// Draws text with a local-to-world matrix and canvas camera transform.
            /// </summary>
            public void DrawTransformed(string text, Vec2 scale, Color color, Flipped flipped, Matrix4 modelMatrix, Vec2 worldTranslation, double worldScale, float viewportHeight, Rectangle? clipRect = null)
            {
                Renderer.Begin(modelMatrix, worldTranslation, worldScale, viewportHeight, flipped, clipRect);
                DrawTransformedText(text, scale, color);
            }

            /// <summary>Draws transformed text in the canvas's logical viewport coordinates.</summary>
            public void DrawTransformed(string text, Vec2 scale, Color color, Flipped flipped, Matrix4 modelMatrix, Vec2 worldTranslation, double worldScale, float viewportWidth, float viewportHeight, Rectangle? clipRect = null)
            {
                Renderer.Begin(modelMatrix, worldTranslation, worldScale, viewportWidth, viewportHeight, flipped, clipRect);
                DrawTransformedText(text, scale, color);
            }

            private void DrawTransformedText(string text, Vec2 scale, Color color)
            {
                SpriteFont.DrawText(Renderer, text, System.Numerics.Vector2.Zero, new FSColor(color.R, color.G, color.B, color.A), scale: new Vector2((float)scale.X, (float)scale.Y));
                Renderer.End();

                var error = GL.GetError();
                if (error != ErrorCode.NoError && error != ErrorCode.InvalidEnum)
                {
                    Logger.Log(LogLevel.Error, $"Error drawing Font '{FilePath}' with the error: '{error.ToString()}'");
                }
            }
        }
    }
}