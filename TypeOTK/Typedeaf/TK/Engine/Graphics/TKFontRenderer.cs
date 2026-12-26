using FontStashSharp.Interfaces;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOTK.Typedeaf.TK.Engine.Graphics;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

namespace TypeOEngine.Typedeaf.TK
{
    namespace Engine.Graphics
    {
        /// <summary>
        /// OpenTK renderer and texture manager used by FontStashSharp to draw glyph quads
        /// </summary>
        internal sealed class TKFontRenderer : IFontStashRenderer2, ITexture2DManager, IDisposable
        {
            private const string VertexSource = @"#version 330 core
layout(location = 0) in vec2 aPosition;
layout(location = 1) in vec2 aTexCoord;
layout(location = 2) in vec4 aColor;
out vec2 texCoord;
out vec4 color;
uniform mat4 projection;
void main(void)
{
    texCoord = aTexCoord;
    color = aColor;
    gl_Position = projection * vec4(aPosition, 0.0, 1.0);
}";

            private const string FragmentSource = @"#version 330 core
in vec2 texCoord;
in vec4 color;
uniform sampler2D texture1;
out vec4 outColor;
void main(void)
{
    outColor = texture(texture1, texCoord) * color;
}";

            private const int FloatsPerVertex = 8;

            private readonly List<int> textures = new List<int>();
            private readonly float[] vertexData = new float[4 * FloatsPerVertex];
            private int program;
            private int projectionLocation;
            private int vao;
            private int vbo;
            private bool resourcesCreated;
            private float offsetX;
            private float offsetY;
            private float rotationOriginX;
            private float rotationOriginY;
            private float rotationCos = 1;
            private float rotationSin;
            private Rectangle? clipRectangle;
            private Flipped currentFlipped;
            private bool useWorldTransform;
            private Matrix4 worldModelMatrix;
            private Vec2 worldTranslation;
            private float worldScale;
            private float viewportHeight;

            public ITexture2DManager TextureManager => this;

            /// <summary>
            /// Sets the origin the glyph quads are drawn relative to. Glyph space is y-down, the screen is y-up.
            /// </summary>
            public void Begin(float x, float y)
            {
                Begin(x, y, Flipped.None);
            }

            /// <summary>
            /// Sets the origin the glyph quads are drawn relative to. Glyph space is y-down, the screen is y-up.
            /// </summary>
            public void Begin(float x, float y, Flipped flipped)
            {
                CreateResources();

                offsetX = x;
                offsetY = y;
                rotationOriginX = x;
                rotationOriginY = y;
                rotationCos = 1;
                rotationSin = 0;
                clipRectangle = null;
                currentFlipped = flipped;
                useWorldTransform = false;

                var viewport = new int[4];
                GL.GetInteger(GetPName.Viewport, viewport);
                var projection = Matrix4.CreateOrthographicOffCenter(0, viewport[2], 0, viewport[3], -1, 1);

                GL.UseProgram(program);
                GL.UniformMatrix4(projectionLocation, false, ref projection);
                GL.Enable(EnableCap.Blend);
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                GL.BindVertexArray(vao);
            }

            public void Begin(Matrix4 modelMatrix, Vec2 translation, double scale, float height, Flipped flipped, Rectangle? clipRect)
            {
                Begin(0, 0, flipped);
                useWorldTransform = true;
                worldModelMatrix = modelMatrix;
                worldTranslation = translation;
                worldScale = (float)scale;
                viewportHeight = height;
                clipRectangle = clipRect;
            }

            public void Begin(Matrix4 modelMatrix, Vec2 translation, double scale, float width, float height, Flipped flipped, Rectangle? clipRect)
            {
                Begin(modelMatrix, translation, scale, height, flipped, clipRect);
                var projection = Matrix4.CreateOrthographicOffCenter(0, width, 0, height, -1, 1);
                GL.UniformMatrix4(projectionLocation, false, ref projection);
            }

            public void Begin(float x, float y, Flipped flipped, double rotation, float originX, float originY, Rectangle? clipRect)
            {
                Begin(x, y, flipped);

                var radians = rotation * Math.PI / 180.0;
                rotationOriginX = originX;
                rotationOriginY = originY;
                rotationCos = (float)Math.Cos(radians);
                rotationSin = (float)Math.Sin(radians);
                clipRectangle = clipRect;
            }

            public void End()
            {
                GL.BindVertexArray(0);
                GL.BindTexture(TextureTarget.Texture2D, 0);
            }

            public object CreateTexture(int width, int height)
            {
                var handle = GL.GenTexture();
                GL.BindTexture(TextureTarget.Texture2D, handle);
                GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                textures.Add(handle);
                textureSizes[handle] = new System.Drawing.Point(width, height);

                TKGLHelper.CheckGLError("Error creating font texture");
                return handle;
            }

            private readonly Dictionary<int, System.Drawing.Point> textureSizes = new Dictionary<int, System.Drawing.Point>();

            public System.Drawing.Point GetTextureSize(object texture)
            {
                return textureSizes[(int)texture];
            }

            public void SetTextureData(object texture, System.Drawing.Rectangle bounds, byte[] data)
            {
                GL.BindTexture(TextureTarget.Texture2D, (int)texture);
                GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                GL.TexSubImage2D(TextureTarget.Texture2D, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, PixelFormat.Rgba, PixelType.UnsignedByte, data);

                TKGLHelper.CheckGLError("Error uploading font texture data");
            }

            public void DrawQuad(object texture, ref VertexPositionColorTexture topLeft, ref VertexPositionColorTexture topRight, ref VertexPositionColorTexture bottomLeft, ref VertexPositionColorTexture bottomRight)
            {
                // Apply flipping to texture coordinates if needed
                if (currentFlipped != Flipped.None)
                {
                    bool flipHorizontal = currentFlipped == Flipped.Horizontal || currentFlipped == Flipped.Both;
                    bool flipVertical = currentFlipped == Flipped.Vertical || currentFlipped == Flipped.Both;

                    if (flipHorizontal)
                    {
                        // Swap X texture coordinates
                        var tempX = topLeft.TextureCoordinate.X;
                        topLeft.TextureCoordinate.X = topRight.TextureCoordinate.X;
                        topRight.TextureCoordinate.X = tempX;

                        tempX = bottomLeft.TextureCoordinate.X;
                        bottomLeft.TextureCoordinate.X = bottomRight.TextureCoordinate.X;
                        bottomRight.TextureCoordinate.X = tempX;
                    }

                    if (flipVertical)
                    {
                        // Swap Y texture coordinates
                        var tempY = topLeft.TextureCoordinate.Y;
                        topLeft.TextureCoordinate.Y = bottomLeft.TextureCoordinate.Y;
                        bottomLeft.TextureCoordinate.Y = tempY;

                        tempY = topRight.TextureCoordinate.Y;
                        topRight.TextureCoordinate.Y = bottomRight.TextureCoordinate.Y;
                        bottomRight.TextureCoordinate.Y = tempY;
                    }
                }

                if (clipRectangle.HasValue && !ClipQuad(ref topLeft, ref topRight, ref bottomLeft, ref bottomRight, clipRectangle.Value))
                    return;

                // Triangle strip order: top-left, top-right, bottom-left, bottom-right
                WriteVertex(0, ref topLeft);
                WriteVertex(1, ref topRight);
                WriteVertex(2, ref bottomLeft);
                WriteVertex(3, ref bottomRight);

                GL.BindTexture(TextureTarget.Texture2D, (int)texture);
                GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
                GL.BufferData(BufferTarget.ArrayBuffer, vertexData.Length * sizeof(float), vertexData, BufferUsageHint.DynamicDraw);
                GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            }

            private static bool ClipQuad(
                ref VertexPositionColorTexture topLeft,
                ref VertexPositionColorTexture topRight,
                ref VertexPositionColorTexture bottomLeft,
                ref VertexPositionColorTexture bottomRight,
                Rectangle clip)
            {
                var quadLeft = Math.Min(Math.Min(topLeft.Position.X, bottomLeft.Position.X), Math.Min(topRight.Position.X, bottomRight.Position.X));
                var quadTop = Math.Min(Math.Min(topLeft.Position.Y, topRight.Position.Y), Math.Min(bottomLeft.Position.Y, bottomRight.Position.Y));
                var quadRight = Math.Max(Math.Max(topLeft.Position.X, bottomLeft.Position.X), Math.Max(topRight.Position.X, bottomRight.Position.X));
                var quadBottom = Math.Max(Math.Max(topLeft.Position.Y, topRight.Position.Y), Math.Max(bottomLeft.Position.Y, bottomRight.Position.Y));

                var clipLeft = Math.Min(clip.Pos.X, clip.Pos.X + clip.Size.X);
                var clipTop = Math.Min(clip.Pos.Y, clip.Pos.Y + clip.Size.Y);
                var clipRight = Math.Max(clip.Pos.X, clip.Pos.X + clip.Size.X);
                var clipBottom = Math.Max(clip.Pos.Y, clip.Pos.Y + clip.Size.Y);

                var left = (float)Math.Max(quadLeft, clipLeft);
                var top = (float)Math.Max(quadTop, clipTop);
                var right = (float)Math.Min(quadRight, clipRight);
                var bottom = (float)Math.Min(quadBottom, clipBottom);
                if (right <= left || bottom <= top || quadRight <= quadLeft || quadBottom <= quadTop)
                    return false;

                var leftRatio = (left - quadLeft) / (quadRight - quadLeft);
                var rightRatio = (right - quadLeft) / (quadRight - quadLeft);
                var topRatio = (top - quadTop) / (quadBottom - quadTop);
                var bottomRatio = (bottom - quadTop) / (quadBottom - quadTop);

                var originalTopLeft = topLeft.TextureCoordinate;
                var originalTopRight = topRight.TextureCoordinate;
                var originalBottomLeft = bottomLeft.TextureCoordinate;
                var originalBottomRight = bottomRight.TextureCoordinate;

                SetClippedVertex(ref topLeft, left, top, originalTopLeft, originalTopRight, originalBottomLeft, originalBottomRight, leftRatio, topRatio);
                SetClippedVertex(ref topRight, right, top, originalTopLeft, originalTopRight, originalBottomLeft, originalBottomRight, rightRatio, topRatio);
                SetClippedVertex(ref bottomLeft, left, bottom, originalTopLeft, originalTopRight, originalBottomLeft, originalBottomRight, leftRatio, bottomRatio);
                SetClippedVertex(ref bottomRight, right, bottom, originalTopLeft, originalTopRight, originalBottomLeft, originalBottomRight, rightRatio, bottomRatio);
                return true;
            }

            private static void SetClippedVertex(
                ref VertexPositionColorTexture vertex,
                float x,
                float y,
                Vector2 topLeft,
                Vector2 topRight,
                Vector2 bottomLeft,
                Vector2 bottomRight,
                float xRatio,
                float yRatio)
            {
                var top = Vector2.Lerp(topLeft, topRight, xRatio);
                var bottom = Vector2.Lerp(bottomLeft, bottomRight, xRatio);
                vertex.Position = new Vector3(x, y, vertex.Position.Z);
                vertex.TextureCoordinate = Vector2.Lerp(top, bottom, yRatio);
            }

            private void WriteVertex(int index, ref VertexPositionColorTexture vertex)
            {
                var i = index * FloatsPerVertex;
                float x;
                float y;
                if (useWorldTransform)
                {
                    var worldX = vertex.Position.X * worldModelMatrix.M11 + vertex.Position.Y * worldModelMatrix.M21 + worldModelMatrix.M41;
                    var worldY = vertex.Position.X * worldModelMatrix.M12 + vertex.Position.Y * worldModelMatrix.M22 + worldModelMatrix.M42;
                    x = (worldX - (float)worldTranslation.X) * worldScale;
                    y = viewportHeight - (worldY - (float)worldTranslation.Y) * worldScale;
                }
                else
                {
                    x = offsetX + vertex.Position.X;
                    y = offsetY - vertex.Position.Y;
                    if (rotationSin != 0)
                    {
                        var deltaX = x - rotationOriginX;
                        var deltaY = y - rotationOriginY;
                        x = rotationOriginX + deltaX * rotationCos + deltaY * rotationSin;
                        y = rotationOriginY - deltaX * rotationSin + deltaY * rotationCos;
                    }
                }

                vertexData[i + 0] = x;
                vertexData[i + 1] = y;
                vertexData[i + 2] = vertex.TextureCoordinate.X;
                vertexData[i + 3] = vertex.TextureCoordinate.Y;
                vertexData[i + 4] = vertex.Color.R / 255f;
                vertexData[i + 5] = vertex.Color.G / 255f;
                vertexData[i + 6] = vertex.Color.B / 255f;
                vertexData[i + 7] = vertex.Color.A / 255f;
            }

            private void CreateResources()
            {
                if (resourcesCreated) return;

                var vertexShader = CompileShader(ShaderType.VertexShader, VertexSource);
                var fragmentShader = CompileShader(ShaderType.FragmentShader, FragmentSource);

                program = GL.CreateProgram();
                GL.AttachShader(program, vertexShader);
                GL.AttachShader(program, fragmentShader);
                GL.LinkProgram(program);
                GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int success);
                if (success == 0)
                {
                    throw new Exception("Error linking font shader: " + GL.GetProgramInfoLog(program));
                }
                GL.DetachShader(program, vertexShader);
                GL.DetachShader(program, fragmentShader);
                GL.DeleteShader(vertexShader);
                GL.DeleteShader(fragmentShader);

                projectionLocation = GL.GetUniformLocation(program, "projection");

                vao = GL.GenVertexArray();
                vbo = GL.GenBuffer();
                GL.BindVertexArray(vao);
                GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
                var stride = FloatsPerVertex * sizeof(float);
                GL.EnableVertexAttribArray(0);
                GL.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, 0);
                GL.EnableVertexAttribArray(1);
                GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, 2 * sizeof(float));
                GL.EnableVertexAttribArray(2);
                GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, stride, 4 * sizeof(float));
                GL.BindVertexArray(0);

                resourcesCreated = true;
                TKGLHelper.CheckGLError("Error creating font renderer");
            }

            private static int CompileShader(ShaderType type, string source)
            {
                var shader = GL.CreateShader(type);
                GL.ShaderSource(shader, source);
                GL.CompileShader(shader);
                GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
                if (success == 0)
                {
                    throw new Exception("Error compiling font shader: " + GL.GetShaderInfoLog(shader));
                }
                return shader;
            }

            public void Dispose()
            {
                foreach (var texture in textures)
                {
                    GL.DeleteTexture(texture);
                }
                textures.Clear();
                textureSizes.Clear();

                if (resourcesCreated)
                {
                    GL.DeleteProgram(program);
                    GL.DeleteBuffer(vbo);
                    GL.DeleteVertexArray(vao);
                    resourcesCreated = false;
                }
            }
        }
    }
}
