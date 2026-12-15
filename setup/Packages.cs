using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

// Distribute only the application MSI. Each prerequisite is fetched separately
// on explicit request and checked against a known, signed vendor release.
internal sealed class Package
{
    internal readonly string Name, FileName, Url, Sha512, Arguments;
    internal readonly long Size;
    internal static readonly Package Desktop = new Package(
        ".NET 10 Desktop Runtime", "windowsdesktop-runtime.exe",
        "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe",
        "1E4789B5CAE57483BF4F2F1E8FE7580E0FEC466FB440EEFD39230765B2EED77F32BCBE661CA3BC68450446FFB082798C3E628A0388F53096A738A464BF13D58D",
        60025416, "/install /norestart");
    internal static readonly Package Pawn = new Package(
        "PawnIO", "PawnIO_setup.exe",
        "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe",
        "9415A97341DFC69D34C4F7F5081E70782BA712D8EA7D0C2EA2B44A0E90B1567CD53E400B3D29562B723D3763E0FF00116E97E2072D3FEFC3A1821413AA937AFD",
        3410960, "-install");
    internal static readonly Package App = new Package(
        "Atmos Temps", "AtmosTemps.msi", null, Payload.Sha512, Payload.Bytes, null);

    private Package(string name, string fileName, string url, string hash, long size, string arguments)
    {
        Name=name; FileName=fileName; Url=url; Sha512=hash; Size=size; Arguments=arguments;
    }

    internal void WriteTo(Stream output, Action<int> progress, CancellationToken token)
    {
        if (Url==null)
        {
            using (var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(FileName))
            {
                if (input==null) throw new InvalidDataException("The app package is missing from setup.");
                Transfer(input,output,progress,token);
            }
            return;
        }
        // The inbox compiler otherwise opts in to legacy Framework TLS defaults.
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var uri=new Uri(Url);
        for(int redirects=0; redirects<=5; ++redirects)
        {
            token.ThrowIfCancellationRequested();
            if(uri.Scheme!=Uri.UriSchemeHttps) throw new InvalidDataException("An insecure download was refused.");
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect=false;
            request.Timeout=request.ReadWriteTimeout=30000;
            request.UserAgent="AtmosTemps-Setup/0.2";
            using(token.Register(request.Abort))
            using(var response=(HttpWebResponse)request.GetResponse())
            {
                var code=(int)response.StatusCode;
                if(code>=300 && code<400 && response.Headers["Location"]!=null)
                {
                    uri=new Uri(uri,response.Headers["Location"]);
                    continue;
                }
                if(code!=200 || (response.ContentLength>=0 && response.ContentLength!=Size))
                    throw new InvalidDataException("Unexpected download. Nothing was run.");
                using(var input=response.GetResponseStream()) Transfer(input,output,progress,token);
                return;
            }
        }
        throw new InvalidDataException("Too many download redirects.");
    }

    private void Transfer(Stream input, Stream output, Action<int> progress, CancellationToken token)
    {
        long bytes=0;
        int last=-1;
        var buffer=new byte[81920];
        for(;;)
        {
            token.ThrowIfCancellationRequested();
            int count=input.Read(buffer,0,buffer.Length);
            if(count==0) break;
            bytes+=count;
            if(bytes>Size) throw new InvalidDataException("The installer was larger than expected.");
            output.Write(buffer,0,count);
            int percent=(int)(100*bytes/Size);
            if(last!=percent) progress(last=percent);
        }
        if(bytes!=Size) throw new InvalidDataException("Incomplete installer. Please try again.");
    }

    internal void Verify(FileStream file)
    {
        file.Position=0;
        using(var sha=SHA512.Create())
        {
            if(file.Length!=Size || BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=Sha512)
                throw new InvalidDataException("The installer did not match the expected SHA-512 digest. Nothing was run.");
        }
        if(Url!=null) Authenticode.Check(file.Name);
    }

    // Keep the same read lock through verification and process completion.
    internal int Run(Action<int> progress, Action launching, CancellationToken token, InstallOptions options)
    {
        string directory=Path.Combine(Path.GetTempPath(),"AtmosTemps-"+Guid.NewGuid().ToString("N"));
        string path=Path.Combine(directory,FileName);
        Directory.CreateDirectory(directory);
        try
        {
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                WriteTo(output,progress,token);
            using(var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                Verify(locked);
                token.ThrowIfCancellationRequested();
                launching();
                token.ThrowIfCancellationRequested();
                var start=new ProcessStartInfo {
                    FileName=Url==null ? Path.Combine(Environment.SystemDirectory,"msiexec.exe") : path,
                    Arguments=Url==null ? options.InstallerArguments(path) : Arguments,
                    UseShellExecute=true, WorkingDirectory=Environment.SystemDirectory, Verb="runas"
                };
                using(var child=Process.Start(start))
                {
                    if(child==null) throw new IOException("Windows could not start setup.");
                    child.WaitForExit();
                    return child.ExitCode;
                }
            }
        }
        finally
        {
            try { File.Delete(path); Directory.Delete(directory,false); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
    }
}
