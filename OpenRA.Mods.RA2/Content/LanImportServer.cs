using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Mods.RA2.Content
{
	public sealed record LanImportOutcome(bool Success, string Message);
	public sealed record LanImportStatus(string State, string Message, int Files, long ReceivedBytes,
		int ActiveUploads, long CompletedBytes, long TotalBytes);

	// Intentionally uses TcpListener: HttpListener is not supported by the iOS runtime.
	// At most two connections, 16 KiB of headers and 64 KiB of body buffer per connection.
	public sealed class LanImportServer : IAsyncDisposable
	{
		readonly object sync = new();
		readonly TcpListener listener;
		readonly CancellationTokenSource lifetime = new();
		readonly HashSet<TcpClient> clients = new();
		readonly HashSet<Task> handlers = new();
		readonly HashSet<string> reservedPaths = new(StringComparer.OrdinalIgnoreCase);
		readonly List<string> files = new();
		readonly string incoming;
		readonly string temporaryRoot;
		FileStream sessionLease;
		readonly Func<IReadOnlyList<string>, CancellationToken, Action<long, long, string>, Task<LanImportOutcome>> import;
		readonly long maxFileBytes;
		readonly long maxSessionBytes;
		Task acceptTask = Task.CompletedTask;
		Task importTask = Task.CompletedTask;
		Task disposeTask;
		long reservedBytes;
		long receivedBytes;
		long completedBytes;
		long totalBytes;
		int activeUploads;
		int authenticationFailures;
		bool started;
		bool disposed;
		string state = "receiving";
		string message = "Waiting for files / 等待电脑发送文件";
		public bool IsRepublic { get; }
		public string Code { get; } = RandomNumberGenerator.GetInt32(10000, 100000).ToString(CultureInfo.InvariantCulture);
		public string BaseUrl { get; private set; }
		public string ShareUrl => BaseUrl + "#" + Code;
		public string HelpUrl => BaseUrl + "help#" + Code;

		public LanImportServer(string temporaryRoot, IPAddress address,
			Func<IReadOnlyList<string>, CancellationToken, Action<long, long, string>, Task<LanImportOutcome>> import,
			long maxFileBytes = 2L * 1024 * 1024 * 1024, long maxSessionBytes = 8L * 1024 * 1024 * 1024, bool importRepublic = false)
		{
			if (maxFileBytes <= 0 || maxFileBytes > 2L * 1024 * 1024 * 1024 || maxSessionBytes < maxFileBytes || maxSessionBytes > 8L * 1024 * 1024 * 1024)
				throw new ArgumentOutOfRangeException(nameof(maxFileBytes));
			IsRepublic = importRepublic;
			if (importRepublic) { maxFileBytes = Math.Min(maxFileBytes, 512L * 1024 * 1024); maxSessionBytes = Math.Min(maxSessionBytes, 2L * 1024 * 1024 * 1024); }
			this.import = import ?? throw new ArgumentNullException(nameof(import));
			this.maxFileBytes = maxFileBytes;
			this.maxSessionBytes = maxSessionBytes;
			this.temporaryRoot = temporaryRoot ?? throw new ArgumentNullException(nameof(temporaryRoot));
			incoming = Path.Combine(temporaryRoot, "lan-" + Guid.NewGuid().ToString("N"));
			listener = new TcpListener(address ?? throw new ArgumentNullException(nameof(address)), 0);
		}

		public void Start()
		{
			lock (sync)
			{
				if (disposed || started) throw new InvalidOperationException("Session already started or stopped.");
				Directory.CreateDirectory(temporaryRoot);
				CleanupAbandonedSessions(temporaryRoot);
				// Create and lock the sibling lease before exposing the directory to cleanup.
				sessionLease = new FileStream(incoming + ".lease", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
				Directory.CreateDirectory(incoming);
				listener.Start(2);
				var endpoint = (IPEndPoint)listener.LocalEndpoint;
				BaseUrl = $"http://{endpoint.Address}:{endpoint.Port}/";
				started = true;
				acceptTask = AcceptAsync();
			}
		}

		static void CleanupAbandonedSessions(string root)
		{
			foreach (var directory in Directory.EnumerateDirectories(root, "lan-*"))
			{
				var name = Path.GetFileName(directory);
				if (name.Length != 36 || !Guid.TryParseExact(name.Substring(4), "N", out _)) continue;
				var leasePath = directory + ".lease";
				try
				{
					if (!Directory.Exists(directory) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
					using (var lease = new FileStream(leasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
						if (Directory.Exists(directory)) Directory.Delete(directory, true);
					File.Delete(leasePath);
				}
				catch (IOException) { /* A live session owns its lease, or another cleanup won. */ }
				catch (UnauthorizedAccessException e) { Console.Error.WriteLine($"LAN stale-session cleanup: {e.Message}"); }
			}
		}

		public LanImportStatus GetStatus()
		{
			lock (sync) return new LanImportStatus(state, message, files.Count, receivedBytes, activeUploads, completedBytes, totalBytes);
		}

		async Task AcceptAsync()
		{
			try
			{
				while (!lifetime.IsCancellationRequested)
				{
					var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
					lock (sync)
					{
						if (disposed || clients.Count >= 2) { client.Dispose(); continue; }
						clients.Add(client);
						var task = HandleAsync(client);
						handlers.Add(task);
						_ = task.ContinueWith(t => { lock (sync) handlers.Remove(t); }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
					}
				}
			}
			catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is OperationCanceledException)
			{
				if (!lifetime.IsCancellationRequested)
				{
					Console.Error.WriteLine($"LAN import listener failed: {e}");
					lock (sync) { state = "error"; message = "Connection stopped. Reopen computer import."; }
				}
			}
		}

		async Task HandleAsync(TcpClient client)
		{
			using (client)
			using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
			{
				timeout.CancelAfter(TimeSpan.FromMinutes(15));
				try
				{
					var stream = client.GetStream();
					var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
					if (!request.Headers.TryGetValue("Host", out var host) || host != new Uri(BaseUrl).Authority)
						throw new HttpError(403, "Invalid host.");
					if (request.Headers.TryGetValue("Origin", out var origin) && origin != BaseUrl.TrimEnd('/'))
						throw new HttpError(403, "Invalid origin.");
					if (request.Method == "GET" && (request.Target == "/" || request.Target == "/help"))
					{
						await ReplyAsync(stream, 200, request.Target == "/help" ? LanImportHelpPage.Html : LanImportPage.GetHtml(IsRepublic), timeout.Token, "text/html; charset=utf-8").ConfigureAwait(false);
						return;
					}

					lock (sync)
					{
						if (authenticationFailures >= 20) throw new HttpError(429, "Session locked. Reopen computer import on the device.");
						if (!request.Headers.TryGetValue("X-Import-Code", out var code) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(Code)))
						{ authenticationFailures++; throw new HttpError(401, "Open the complete link copied from your device, including # and its five digits."); }
					}

					if (request.Method == "GET" && request.Target == "/api/status")
						await ReplyAsync(stream, 200, StatusJson(), timeout.Token).ConfigureAwait(false);
					else if (request.Method == "POST" && request.Target.StartsWith("/api/upload?path=", StringComparison.Ordinal))
					{
						await UploadAsync(stream, request, timeout.Token).ConfigureAwait(false);
						await ReplyAsync(stream, 200, StatusJson(), timeout.Token).ConfigureAwait(false);
					}
					else if (request.Method == "POST" && request.Target == "/api/import")
					{
						lock (sync)
						{
							if (disposed || state != "receiving" || activeUploads != 0 || files.Count == 0) throw new HttpError(409, "Finish uploading files before starting import.");
							state = "importing"; totalBytes = 0; completedBytes = 0; message = "Validating / 正在校验";
							var selection = files.ToArray();
							importTask = Task.Run(() => ImportAsync(selection));
						}
						await ReplyAsync(stream, 202, StatusJson(), timeout.Token).ConfigureAwait(false);
					}
					else throw new HttpError(404, "Not found.");
				}
				catch (UnauthorizedAccessException) { await TryErrorAsync(client, 500, "Cannot write temporary files. Check free storage and reopen computer import.", timeout.Token).ConfigureAwait(false); }
				catch (HttpError e) { await TryErrorAsync(client, e.Status, e.Message, timeout.Token).ConfigureAwait(false); }
				catch (Exception e) when (e is IOException || e is SocketException || e is OperationCanceledException || e is ObjectDisposedException) { }
				finally { lock (sync) clients.Remove(client); }
			}
		}

		async Task ImportAsync(string[] selection)
		{
			try
			{
				var result = await import(selection, lifetime.Token, (done, total, phase) =>
				{
					lock (sync) { completedBytes = done; totalBytes = total; if (!string.IsNullOrEmpty(phase)) message = phase; }
				}).ConfigureAwait(false);
				lock (sync) { state = result.Success ? "complete" : "error"; message = result.Message; }
			}
			catch (OperationCanceledException) { lock (sync) { state = "stopped"; message = "Cancelled / 已取消"; } }
			catch (Exception e)
			{
				Console.Error.WriteLine($"LAN import failed: {e}");
				lock (sync) { state = "error"; message = "Import failed. Existing content was preserved. / 导入失败，原有资源已保留。"; }
			}
		}

		public static bool IsSupportedUploadFileName(string name, bool republic) =>
			PublicContentSafetyPolicy.IsSupportedDataFileName(name) || (republic &&
				new[] { ".ini", ".mmx", ".csf", ".shp", ".vxl", ".hva", ".pal", ".png" }.Contains(Path.GetExtension(name).ToLowerInvariant()));

		async Task UploadAsync(NetworkStream stream, Request request, CancellationToken token)
		{
			if (request.Headers.ContainsKey("Transfer-Encoding") || !request.Headers.TryGetValue("Content-Length", out var sizeText) ||
				!long.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size <= 0)
				throw new HttpError(400, "A positive Content-Length is required.");
			if (size > maxFileBytes) throw new HttpError(413, IsRepublic ? "单个 Mod 文件超过 512 MiB 限制。 / Mod file exceeds the 512 MiB limit." : "File exceeds the 2 GiB limit.");
			string relative;
			try { relative = Uri.UnescapeDataString(request.Target.Substring("/api/upload?path=".Length)); }
			catch (UriFormatException) { throw new HttpError(400, "Invalid filename."); }
			if (Path.GetExtension(relative).Equals(".zip", StringComparison.OrdinalIgnoreCase))
				throw new HttpError(400, "请先在电脑解压游戏 ZIP，再选择文件夹。地图 ZIP 请使用设备上的导入地图入口。 / Extract retail ZIP files on your computer first, then choose the folder. Use Import Maps on the device for map ZIP files.");
			var segments = relative.Split('/');
			if (relative.Length > 768 || segments.Length > 12 || segments.Any(s => string.IsNullOrWhiteSpace(s) || s == "." || s == ".." || s.Length > 180 || s.Any(c => c < 32 || "\\:*?\"<>|".Contains(c))) ||
				!IsSupportedUploadFileName(relative, IsRepublic))
				throw new HttpError(400, "Choose supported game data files; paths must remain inside the selected folder.");
			long transferBytes = 0;
			if (request.Headers.TryGetValue("X-Transfer-Bytes", out var transferText) &&
				(!long.TryParse(transferText, NumberStyles.None, CultureInfo.InvariantCulture, out transferBytes) || transferBytes < size || transferBytes > maxSessionBytes))
				throw new HttpError(400, "Invalid total transfer size.");
			var destination = Path.Combine(incoming, relative);
			var partial = Path.Combine(incoming, ".partial-" + Guid.NewGuid().ToString("N"));
			lock (sync)
			{
				if (disposed || state != "receiving") throw new HttpError(409, "Uploads are closed during import.");
				if (reservedPaths.Contains(relative)) throw new HttpError(409, "File already uploaded.");
				if (reservedPaths.Count >= 2048 || reservedBytes > maxSessionBytes - size) throw new HttpError(413, "Session exceeds 2048 files or 8 GiB.");
				reservedPaths.Add(relative); reservedBytes += size; activeUploads++;
				totalBytes = Math.Max(totalBytes, Math.Max(transferBytes, reservedBytes));
			}
			var published = false;
			long received = 0;
			try
			{
				using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
				{
					var buffer = new byte[65536];
					while (received < size)
					{
						using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
						idle.CancelAfter(TimeSpan.FromSeconds(30));
						var count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, size - received)), idle.Token).ConfigureAwait(false);
						if (count == 0) throw new IOException("Upload disconnected.");
						await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
						received += count;
						lock (sync) { receivedBytes += count; message = relative; }
					}
				}
				token.ThrowIfCancellationRequested();
				Directory.CreateDirectory(Path.GetDirectoryName(destination));
				File.Move(partial, destination);
				lock (sync) { files.Add(destination); published = true; }
			}
			finally
			{
				if (File.Exists(partial)) File.Delete(partial);
				lock (sync)
				{
					activeUploads--;
					if (!published) { reservedPaths.Remove(relative); reservedBytes -= size; receivedBytes -= received; }
				}
			}
		}

		string StatusJson()
		{
			var s = GetStatus();
			using var output = new MemoryStream();
			using (var json = new Utf8JsonWriter(output))
			{
				json.WriteStartObject();
				json.WriteString("state", s.State);
				json.WriteString("message", s.Message);
				json.WriteNumber("files", s.Files);
				json.WriteNumber("receivedBytes", s.ReceivedBytes);
				json.WriteNumber("activeUploads", s.ActiveUploads);
				json.WriteNumber("completedBytes", s.CompletedBytes);
				json.WriteNumber("totalBytes", s.TotalBytes);
				json.WriteEndObject();
			}
			return Encoding.UTF8.GetString(output.ToArray());
		}

		static string ErrorJson(string message)
		{
			using var output = new MemoryStream();
			using (var json = new Utf8JsonWriter(output))
			{
				json.WriteStartObject(); json.WriteString("message", message); json.WriteEndObject();
			}
			return Encoding.UTF8.GetString(output.ToArray());
		}

		sealed record Request(string Method, string Target, Dictionary<string, string> Headers);
		[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "Private exception used only to return HTTP parse errors inside this server.")]
		sealed class HttpError : Exception { public int Status { get; } public HttpError(int status, string message) : base(message) { Status = status; } }
		static async Task<Request> ReadRequestAsync(NetworkStream stream, CancellationToken token)
		{
			using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
			deadline.CancelAfter(TimeSpan.FromSeconds(10));
			var bytes = new byte[16384];
			var count = 0;
			while (count < bytes.Length)
			{
				if (await stream.ReadAsync(bytes.AsMemory(count, 1), deadline.Token).ConfigureAwait(false) == 0) throw new IOException("Disconnected.");
				count++;
				if (count >= 4 && bytes[count-4] == 13 && bytes[count-3] == 10 && bytes[count-2] == 13 && bytes[count-1] == 10) break;
			}
			if (count == bytes.Length) throw new HttpError(431, "Headers too large.");
			var lines = Encoding.ASCII.GetString(bytes, 0, count - 4).Split(new[] { "\r\n" }, StringSplitOptions.None);
			var first = lines[0].Split(' ');
			if (first.Length != 3 || first[2] != "HTTP/1.1" || !first[1].StartsWith("/", StringComparison.Ordinal)) throw new HttpError(400, "Invalid request.");
			var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var line in lines.Skip(1))
			{
				var colon = line.IndexOf(':');
				if (colon <= 0 || !headers.TryAdd(line.Substring(0, colon), line.Substring(colon+1).Trim())) throw new HttpError(400, "Invalid or duplicate header.");
			}
			return new Request(first[0], first[1], headers);
		}

		static async Task TryErrorAsync(TcpClient client, int status, string message, CancellationToken token)
		{
			try { await ReplyAsync(client.GetStream(), status, ErrorJson(message), token).ConfigureAwait(false); }
			catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is OperationCanceledException) { }
		}

		static async Task ReplyAsync(NetworkStream stream, int status, string body, CancellationToken token, string type = "application/json; charset=utf-8")
		{
			var bytes = Encoding.UTF8.GetBytes(body);
			var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Response\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n\r\n");
			await stream.WriteAsync(header.AsMemory(), token).ConfigureAwait(false);
			await stream.WriteAsync(bytes.AsMemory(), token).ConfigureAwait(false);
		}

		public ValueTask DisposeAsync()
		{
			lock (sync) return new ValueTask(disposeTask ??= StopAsync());
		}

		async Task StopAsync()
		{
			Task[] pending;
			lock (sync)
			{
				disposed = true; lifetime.Cancel(); listener.Stop();
				foreach (var client in clients.ToArray()) client.Dispose();
				pending = handlers.Concat(new[] { acceptTask, importTask }).ToArray();
			}
			try
			{
				await Task.WhenAll(pending).ConfigureAwait(false);
				if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
			}
			finally
			{
				sessionLease?.Dispose();
				File.Delete(incoming + ".lease");
				lifetime.Dispose();
			}
		}
	}
}
