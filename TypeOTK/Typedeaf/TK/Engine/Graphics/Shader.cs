using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using System.Text;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOTK.Typedeaf.TK.Engine.Graphics;
using Color = TypeOEngine.Typedeaf.Core.Common.Color;

namespace TypeOEngine.Typedeaf.TK
{
    namespace Engine.Graphics
    {
        /// <summary>Compiles and links a vertex/fragment shader program and sets uniforms on it.</summary>
        public class Shader
        {
            /// <summary>Gets the path of the vertex shader source file.</summary>
            public string VertexShaderSourcePath { get; private set; }
            /// <summary>Gets the vertex shader source code.</summary>
            public string VertexShaderSource { get; private set; }
            /// <summary>Gets the path of the fragment shader source file.</summary>
            public string FragmentShaderSourcePath { get; private set; }
            /// <summary>Gets the fragment shader source code.</summary>
            public string FragmentShaderSource { get; private set; }

            /// <summary>Gets the OpenGL program handle.</summary>
            public int Handle { get; private set; }

            private readonly Dictionary<string, int> UniformLocations;

            /// <summary>Initializes a new instance of the <see cref="Shader"/> class by loading and linking the shader sources.</summary>
            /// <param name="vertexShaderSourcePath">The path of the vertex shader source.</param>
            /// <param name="fragmentShaderSourcePath">The path of the fragment shader source.</param>
            public Shader(string vertexShaderSourcePath, string fragmentShaderSourcePath)
            {
                Handle = GL.CreateProgram();
                var vertexshader = LoadVertexShader(vertexShaderSourcePath);
                var fragmentshader = LoadFragmentShader(fragmentShaderSourcePath);

                GL.AttachShader(Handle, vertexshader);
                GL.AttachShader(Handle, fragmentshader);
                GL.LinkProgram(Handle);
                GL.GetProgram(Handle, GetProgramParameterName.LinkStatus, out int success);
                if (success == 0)
                {
                    throw new Exception("Error: ");
                }
                GL.DetachShader(Handle, vertexshader);
                GL.DetachShader(Handle, fragmentshader);
                GL.DeleteShader(fragmentshader);
                GL.DeleteShader(vertexshader);

                UniformLocations = new Dictionary<string, int>();
                GL.GetProgram(Handle, GetProgramParameterName.ActiveUniforms, out var numberOfUniforms);
                for (var i = 0; i < numberOfUniforms; i++)
                {
                    var key = GL.GetActiveUniform(Handle, i, out _, out _);
                    var location = GL.GetUniformLocation(Handle, key);
                    UniformLocations.Add(key, location);
                }

                TKGLHelper.CheckGLError();
            }

            private int LoadVertexShader(string vertexShaderSourcePath)
            {
                VertexShaderSourcePath = vertexShaderSourcePath;
                var source = "";
                var shader = LoadShader(VertexShaderSourcePath, ref source, ShaderType.VertexShader);
                VertexShaderSource = source;
                return shader;
            }

            private int LoadFragmentShader(string fragmentShaderSourcePath)
            {
                FragmentShaderSourcePath = fragmentShaderSourcePath;
                var source = "";
                var shader = LoadShader(FragmentShaderSourcePath, ref source, ShaderType.FragmentShader);
                FragmentShaderSource = source;
                return shader;
            }

            private int LoadShader(string path, ref string source, ShaderType shaderType)
            {
                if (string.IsNullOrEmpty(path)) return -1;

                using (StreamReader reader = new StreamReader(path, Encoding.UTF8))
                {
                    source = reader.ReadToEnd();
                }
                if (string.IsNullOrEmpty(source)) return -1;

                var shader = GL.CreateShader(shaderType);
                GL.ShaderSource(shader, source);

                GL.CompileShader(shader);
                GL.GetShader(shader, ShaderParameter.CompileStatus, out int success);
                if (success == 0)
                {
                    string infoLog = GL.GetShaderInfoLog(shader);
                    throw new Exception("Error: " + infoLog);
                }

                TKGLHelper.CheckGLError();

                return shader;
            }

            /// <summary>Sets an integer uniform.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="value">The value.</param>
            public void Set(string name, int value)
            {
                Use();
                GL.Uniform1(UniformLocations[name], value);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Sets a float uniform.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="value">The value.</param>
            public void Set(string name, float value)
            {
                Use();
                GL.Uniform1(UniformLocations[name], value);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Sets a vec4 uniform from a color.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="value">The color.</param>
            public void Set(string name, Color value)
            {
                Use();
                GL.Uniform4(UniformLocations[name], new Color4(value.Rf, value.Gf, value.Bf, value.Af));
                TKGLHelper.CheckGLError();
            }

            /// <summary>Sets a vec4 uniform.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="x">The X component.</param>
            /// <param name="y">The Y component.</param>
            /// <param name="z">The Z component.</param>
            /// <param name="w">The W component.</param>
            public void Set(string name, double x, double y, double z, double w)
            {
                Use();
                GL.Uniform4(UniformLocations[name], (float)x, (float)y, (float)z, (float)w);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Sets a vec3 uniform.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="value">The vector.</param>
            public void Set(string name, Vec3 value)
            {
                Use();
                GL.Uniform3(UniformLocations[name], value.X, value.Y, value.Z);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Sets a mat4 uniform.</summary>
            /// <param name="name">The uniform name.</param>
            /// <param name="matrix">The matrix.</param>
            public void Set(string name, Matrix4 matrix)
            {
                Use();
                GL.UniformMatrix4(UniformLocations[name], true, ref matrix);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Deletes the OpenGL program.</summary>
            public void Cleanup()
            {
                GL.DeleteProgram(Handle);
                TKGLHelper.CheckGLError();
            }

            /// <summary>Activates this program for subsequent draw calls.</summary>
            public void Use()
            {
                GL.UseProgram(Handle);
                TKGLHelper.CheckGLError();
            }
        }
    }
}