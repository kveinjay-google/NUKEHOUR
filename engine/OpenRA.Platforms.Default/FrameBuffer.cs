#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Diagnostics;
using System.IO;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
	sealed class FrameBuffer : ThreadAffine, IFrameBuffer
	{
		readonly ITexture texture;
		readonly Size size;
		readonly Color clearColor;
		uint framebuffer, depth;
		bool disposed;
		bool scissored;

		public FrameBuffer(Size size, ITextureInternal texture, Color clearColor)
		{
			this.size = size;
			this.clearColor = clearColor;
			if (!Exts.IsPowerOf2(size.Width) || !Exts.IsPowerOf2(size.Height))
				throw new InvalidDataException($"Frame buffer size ({size.Width}x{size.Height}) must be a power of two");

			this.texture = texture;
			var operation = "generate framebuffer";
			try
			{
				OpenGL.glGenFramebuffers(1, out framebuffer);
				OpenGL.CheckGLError();
				operation = "bind framebuffer";
				OpenGL.SetFramebuffer(OpenGL.GL_FRAMEBUFFER, framebuffer);
				OpenGL.CheckGLError();

				// Color
				operation = "allocate color texture";
				texture.SetEmpty(size.Width, size.Height);
				operation = "attach color texture";
				OpenGL.glFramebufferTexture2D(OpenGL.GL_FRAMEBUFFER, OpenGL.GL_COLOR_ATTACHMENT0, OpenGL.GL_TEXTURE_2D, texture.ID, 0);
				OpenGL.CheckGLError();

				// Depth
				operation = "generate depth renderbuffer";
				OpenGL.glGenRenderbuffers(1, out depth);
				OpenGL.CheckGLError();

				operation = "bind depth renderbuffer";
				OpenGL.glBindRenderbuffer(OpenGL.GL_RENDERBUFFER, depth);
				OpenGL.CheckGLError();

				var glDepth = OpenGL.Profile == GLProfile.Embedded ? OpenGL.GL_DEPTH_COMPONENT16 : OpenGL.GL_DEPTH_COMPONENT;
				operation = "allocate depth storage";
				OpenGL.glRenderbufferStorage(OpenGL.GL_RENDERBUFFER, glDepth, size.Width, size.Height);
				OpenGL.CheckGLError();

				operation = "attach depth renderbuffer";
				OpenGL.glFramebufferRenderbuffer(OpenGL.GL_FRAMEBUFFER, OpenGL.GL_DEPTH_ATTACHMENT, OpenGL.GL_RENDERBUFFER, depth);
				OpenGL.CheckGLError();

				// Test for completeness
				operation = "check completeness";
				var status = OpenGL.glCheckFramebufferStatus(OpenGL.GL_FRAMEBUFFER);
				if (status != OpenGL.GL_FRAMEBUFFER_COMPLETE)
				{
					var error = $"Error creating framebuffer {size.Width}x{size.Height}: {status}\n{new StackTrace()}";
					try { OpenGL.WriteGraphicsLog(error); }
					catch (Exception) { /* Preserve the framebuffer status if diagnostic collection fails. */ }
					throw new InvalidOperationException($"Framebuffer status=0x{status:X}");
				}

				operation = "restore default framebuffer";
				// Restore default buffer
				OpenGL.SetFramebuffer(OpenGL.GL_FRAMEBUFFER, 0);
				OpenGL.CheckGLError();
			}
			catch (Exception e)
			{
				// Preserve the allocation failure even if cleanup also fails.
				try
				{
					OpenGL.SetFramebuffer(OpenGL.GL_FRAMEBUFFER, 0);
				}
				catch (Exception) { }
				try
				{
					if (framebuffer != 0)
						OpenGL.glDeleteFramebuffers(1, ref framebuffer);
				}
				catch (Exception) { }
				try
				{
					if (depth != 0)
						OpenGL.glDeleteRenderbuffers(1, ref depth);
				}
				catch (Exception) { }
				try { texture.Dispose(); }
				catch (Exception) { }
				var message = $"Framebuffer {size.Width}x{size.Height} failed during {operation}: {e.Message}";
				if (e is OutOfMemoryException)
					throw new OutOfMemoryException(message, e);
				throw new InvalidOperationException(message, e);
			}

		}

		static int[] ViewportRectangle()
		{
			var v = new int[4];
			OpenGL.glGetIntegerv(OpenGL.GL_VIEWPORT, out v[0]);
			OpenGL.CheckGLError();
			return v;
		}

		int[] cv = new int[4];
		public void Bind()
		{
			VerifyThreadAffinity();

			// Cache viewport rect to restore when unbinding
			cv = ViewportRectangle();

			OpenGL.glFlush();
			OpenGL.CheckGLError();
			OpenGL.SetFramebuffer(OpenGL.GL_FRAMEBUFFER, framebuffer);
			OpenGL.CheckGLError();
			OpenGL.glViewport(0, 0, size.Width, size.Height);
			OpenGL.CheckGLError();
			OpenGL.glClearColor(clearColor.R, clearColor.G, clearColor.B, clearColor.A);
			OpenGL.CheckGLError();
			OpenGL.glClear(OpenGL.GL_COLOR_BUFFER_BIT | OpenGL.GL_DEPTH_BUFFER_BIT);
			OpenGL.CheckGLError();
		}

		public void Unbind()
		{
			if (scissored)
				throw new InvalidOperationException("Attempting to unbind FrameBuffer with an active scissor region.");

			VerifyThreadAffinity();
			OpenGL.glFlush();
			OpenGL.CheckGLError();
			OpenGL.SetFramebuffer(OpenGL.GL_FRAMEBUFFER, 0);
			OpenGL.CheckGLError();
			// UIKit can resize the drawable while the cached viewport still describes the previous screen.
			if (OperatingSystem.IsIOS())
				OpenGL.SetIOSDrawableViewport();
			else
				OpenGL.glViewport(cv[0], cv[1], cv[2], cv[3]);
			OpenGL.CheckGLError();
		}

		public void EnableScissor(Rectangle rect)
		{
			VerifyThreadAffinity();

			OpenGL.glScissor(rect.X, rect.Y, Math.Max(rect.Width, 0), Math.Max(rect.Height, 0));
			OpenGL.CheckGLError();
			OpenGL.glEnable(OpenGL.GL_SCISSOR_TEST);
			OpenGL.CheckGLError();
			scissored = true;
		}

		public void DisableScissor()
		{
			VerifyThreadAffinity();
			OpenGL.glDisable(OpenGL.GL_SCISSOR_TEST);
			OpenGL.CheckGLError();
			scissored = false;
		}

		public ITexture Texture
		{
			get
			{
				VerifyThreadAffinity();
				return texture;
			}
		}

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;
			texture.Dispose();

			OpenGL.glDeleteFramebuffers(1, ref framebuffer);
			OpenGL.CheckGLError();
			OpenGL.glDeleteRenderbuffers(1, ref depth);
			OpenGL.CheckGLError();
		}
	}
}
