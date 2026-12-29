using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace OpenRA.Network
{
	public static class LocalSocketPair
	{
		const int UnixDomain = 1;
		const int StreamSocket = 1;

		// Darwin creates both ends already connected, without an IP listener or a socket file.
		[DllImport("libSystem.B.dylib", EntryPoint = "socketpair", SetLastError = true)]
		static extern int SocketPair(int domain, int type, int protocol, [Out] int[] descriptors);

		// The native descriptors are already connected. NetworkStream rejects adopted
		// descriptors on iOS when Socket.Connected has not been initialized by Connect.
		public static Stream OpenStream(Socket socket) => new PairStream(socket);

		sealed class PairStream : Stream
		{
			readonly Socket socket;
			public PairStream(Socket socket) { this.socket = socket; }
			public override bool CanRead => true;
			public override bool CanWrite => true;
			public override bool CanSeek => false;
			public override long Length => throw new NotSupportedException();
			public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Flush() { }

			public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
			public override int Read(Span<byte> buffer) => socket.Receive(buffer, SocketFlags.None);

			public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
			public override void Write(ReadOnlySpan<byte> buffer)
			{
				while (!buffer.IsEmpty)
					buffer = buffer.Slice(CheckSent(socket.Send(buffer, SocketFlags.None)));
			}

			public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
			{
				while (!buffer.IsEmpty)
				{
					var sent = await socket.SendAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);
					buffer = buffer.Slice(CheckSent(sent));
				}
			}

			static int CheckSent(int sent) => sent > 0 ? sent : throw new IOException("Local socket closed during write.");
		}

		public static (Socket Client, Socket Server) Create()
		{
			var descriptors = new int[2];
			if (SocketPair(UnixDomain, StreamSocket, 0, descriptors) != 0)
				throw new Win32Exception(Marshal.GetLastPInvokeError());

			var clientHandle = new SafeSocketHandle((System.IntPtr)descriptors[0], true);
			var serverHandle = new SafeSocketHandle((System.IntPtr)descriptors[1], true);
			try
			{
				return (new Socket(clientHandle), new Socket(serverHandle));
			}
			catch
			{
				clientHandle.Dispose();
				serverHandle.Dispose();
				throw;
			}
		}
	}
}
