using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace EInvoice.Validation;

/// <summary>Trusted host configuration for a separate validation worker.</summary>
public sealed record ValidationWorkerOptions(string Executable, IReadOnlyList<string> Arguments,
 TimeSpan Timeout, long MaxWorkingSetBytes, long MaxManagedHeapBytes, string? LinuxCgroupRoot = null);

/// <summary>Worker protocol metadata; the XML bytes follow as a separate framed payload.</summary>
public sealed record ValidationWorkerRequest(string PackageRoot, string Version, int XmlLength);
public sealed record ValidationWorkerResponse(Result? Result, string? Error);

/// <summary>
/// Runs a portable rules package in a child process with a timeout, managed heap cap,
/// bounded IPC and working-set monitoring. A delegated Linux cgroup v2 root provides
/// a hard memory limit. The worker executable and rule package must be trusted
/// application configuration. This is not a filesystem or network sandbox.
/// </summary>
public sealed class IsolatedValidator
{
 private const int MaxMetadata=16_384, MaxXml=40_000_000, MaxOutput=8_000_000, MaxError=1_000_000;
 private readonly ValidationWorkerOptions options;
 public IsolatedValidator(ValidationWorkerOptions options)
 {
  ArgumentNullException.ThrowIfNull(options);
  if(string.IsNullOrWhiteSpace(options.Executable) || options.Arguments is null || options.Arguments.Any(x=>x is null) ||
     options.Timeout<=TimeSpan.Zero || options.Timeout>TimeSpan.FromHours(1) ||
     options.MaxWorkingSetBytes<64_000_000 || options.MaxManagedHeapBytes<32_000_000 || options.MaxManagedHeapBytes>options.MaxWorkingSetBytes ||
     options.LinuxCgroupRoot is not null && (!OperatingSystem.IsLinux() || !Path.IsPathFullyQualified(options.LinuxCgroupRoot)))
   throw new ArgumentException("Invalid validation worker limits",nameof(options));
  this.options=options with { Arguments=Array.AsReadOnly(options.Arguments.ToArray()) };
 }

 public async Task<Result> ValidateAsync(byte[] xml,string packageRoot,string version,CancellationToken cancellationToken=default)
 {
  ArgumentNullException.ThrowIfNull(xml);
  ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);
  ArgumentException.ThrowIfNullOrWhiteSpace(version);
  if(xml.Length>MaxXml) return Failure("XML input exceeds byte limit");
  var metadata=JsonSerializer.SerializeToUtf8Bytes(new ValidationWorkerRequest(Path.GetFullPath(packageRoot),version,xml.Length));
  if(metadata.Length>MaxMetadata) return Failure("Worker request metadata exceeds limit");
  var start=new ProcessStartInfo(options.Executable) { UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true, CreateNoWindow=true };
  foreach(var argument in options.Arguments) start.ArgumentList.Add(argument);
  // The CLR value is hexadecimal. Remove per-heap overrides so the aggregate cap applies.
  foreach(var suffix in new[]{"LOH","POH","SOH","LOHPercent","POHPercent","SOHPercent"}) {
   start.Environment.Remove("DOTNET_GCHeapHardLimit"+suffix);
   start.Environment.Remove("COMPlus_GCHeapHardLimit"+suffix);
  }
  start.Environment.Remove("COMPlus_GCHeapHardLimit");
  start.Environment["DOTNET_GCHeapHardLimit"]=options.MaxManagedHeapBytes.ToString("X",CultureInfo.InvariantCulture);
  using var process=new Process { StartInfo=start };
  using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
  limit.CancelAfter(options.Timeout);
  int memoryExceeded=0;
  string? cgroup=null;
  void Kill() { try { if(!process.HasExited) process.Kill(entireProcessTree:true); } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {} }
  try
  {
   cancellationToken.ThrowIfCancellationRequested();
   if(options.LinuxCgroupRoot is not null) {
    // The parent must receive a delegated cgroup v2 directory with the memory
    // controller enabled. The worker blocks on stdin until it is moved into it.
    cgroup=Path.Combine(options.LinuxCgroupRoot,"einvoice-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(cgroup);
    File.WriteAllText(Path.Combine(cgroup,"memory.max"),options.MaxWorkingSetBytes.ToString(CultureInfo.InvariantCulture));
    File.WriteAllText(Path.Combine(cgroup,"memory.swap.max"),"0");
   }
   if(!process.Start()) return Failure("Validation worker failed to start");
   if(cgroup is not null) File.WriteAllText(Path.Combine(cgroup,"cgroup.procs"),process.Id.ToString(CultureInfo.InvariantCulture));
   async Task WriteRequest() {
    var header=new byte[4];
    BinaryPrimitives.WriteInt32BigEndian(header,metadata.Length);
    await process.StandardInput.BaseStream.WriteAsync(header,limit.Token);
    await process.StandardInput.BaseStream.WriteAsync(metadata,limit.Token);
    await process.StandardInput.BaseStream.WriteAsync(xml,limit.Token);
    await process.StandardInput.BaseStream.FlushAsync(limit.Token);
    process.StandardInput.Close();
   }
   async Task<byte[]> ReadBounded(Stream stream,int maximum) {
    using var output=new MemoryStream();
    var buffer=new byte[8192];
    while(true) {
     int count=await stream.ReadAsync(buffer,limit.Token);
     if(count==0) break;
     if(output.Length+count>maximum) { Kill(); throw new InvalidDataException("Worker output exceeds limit"); }
     output.Write(buffer,0,count);
    }
    return output.ToArray();
   }
   async Task Monitor() {
    while(!process.HasExited) {
     try {
      process.Refresh();
      if(process.WorkingSet64>options.MaxWorkingSetBytes) { Interlocked.Exchange(ref memoryExceeded,1); Kill(); return; }
     } catch(InvalidOperationException) when(process.HasExited) { return; }
     await Task.Delay(25,limit.Token);
    }
   }
   var input=WriteRequest();
   var stdout=ReadBounded(process.StandardOutput.BaseStream,MaxOutput);
   var stderr=ReadBounded(process.StandardError.BaseStream,MaxError);
   var exit=process.WaitForExitAsync(limit.Token);
   var monitor=Monitor();
   await Task.WhenAll(input,stdout,stderr,exit,monitor);
   if(Volatile.Read(ref memoryExceeded)!=0) return Failure("Validation worker exceeded memory limit");
   if(process.ExitCode!=0) return Failure("Validation worker failed");
   var reply=JsonSerializer.Deserialize<ValidationWorkerResponse>(await stdout);
   if(reply?.Result is null || reply.Error is not null) return Failure("Validation worker returned an incomplete response");
   return reply.Result;
  }
  catch(OperationCanceledException) when(!cancellationToken.IsCancellationRequested) { return Failure("Validation worker exceeded time limit"); }
  catch(OperationCanceledException) { throw; }
  catch(Exception e) when(e is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) {
   return Failure(Volatile.Read(ref memoryExceeded)!=0 ? "Validation worker exceeded memory limit" : "Validation worker failed");
  }
  finally {
   Kill();
   if(cgroup is not null) {
    try { if(!process.HasExited) await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
    catch(Exception e) when(e is InvalidOperationException or TimeoutException) {}
    try { Directory.Delete(cgroup); }
    catch(Exception e) when(e is IOException or UnauthorizedAccessException) {}
   }
  }
 }
 private static Result Failure(string message)=>new([new Issue("isolation","error",message)],false);
}
