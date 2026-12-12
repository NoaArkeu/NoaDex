using System.IO.Compression;

namespace NoaDex.Mobile;

/// <summary>Install the small page shell first; library and seed follow on a worker.</summary>
internal sealed class StartupAssets(string root, Func<string,Stream> open)
{
    // Keep compatibility with the unchanged website packaged in alpha1-alpha4.
    private const string SiteVersion="android-1.2.1-moves-v1";
    private string Site=>Path.Combine(root,"site");
    private string CompleteStamp=>Path.Combine(root,"site-version.txt");
    private string ShellStamp=>Path.Combine(root,"site-shell-version.txt");
    private static bool Matches(string path)=>File.Exists(path)&&File.ReadAllText(path)==SiteVersion;

    internal void PrepareShell()
    {
        if(!Matches(CompleteStamp)&&!Matches(ShellStamp))
        {
            if(Directory.Exists(Site))
            {
                string backup=Path.Combine(root,"data/tracker-backup/site-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                Directory.Move(Site,backup);
            }
            Extract("site.zip",Site,e=>!e.FullName.StartsWith("library/",StringComparison.Ordinal),false);
            WriteStamp(ShellStamp);
        }
        // The bridge changes independently of the packaged site version.
        Directory.CreateDirectory(Site);
        using var bridge=open("mobile-ui.js");WriteAtomic(Path.Combine(Site,"android-bridge.js"),bridge);
    }

    internal void PrepareData()
    {
        if(!Matches(CompleteStamp))
        {
            Extract("site.zip",Site,e=>e.FullName.StartsWith("library/",StringComparison.Ordinal),false);
            WriteStamp(CompleteStamp);
        }
        // Install the index last. An interrupted fresh install cannot look like
        // a complete vault, and retry never overwrites existing personal files.
        const string index="data/master_vault/vault_index.json";
        if(!File.Exists(Path.Combine(root,index)))
        {
            Extract("master-vault.zip",root,e=>e.FullName!=index,true);
            Extract("master-vault.zip",root,e=>e.FullName==index,true);
        }
    }

    private void Extract(string asset,string target,Func<ZipArchiveEntry,bool> select,bool preserveExisting)
    {
        using var stream=open(asset);using var zip=new ZipArchive(stream);
        foreach(var entry in zip.Entries.Where(select))
        {
            string full=Path.GetFullPath(Path.Combine(target,entry.FullName));
            if(!full.StartsWith(Path.GetFullPath(target)+Path.DirectorySeparatorChar,StringComparison.Ordinal))
                throw new InvalidDataException("资源路径越界");
            if(string.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(full);continue;}
            if(preserveExisting&&File.Exists(full))continue;
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            using var input=entry.Open();
            if(preserveExisting)WriteAtomic(full,input);
            else{
                // Site groups are inaccessible until their completion stamp.
                // A retry rewrites the entire group, so per-file renames add
                // no recovery benefit here. The user seed does require them.
                using var output=File.Create(full);input.CopyTo(output);
            }
        }
    }

    private static void WriteAtomic(string path,Stream input)
    {
        string temporary=path+".installing";
        using(var output=File.Create(temporary))input.CopyTo(output);
        File.Move(temporary,path,true);
    }
    private static void WriteStamp(string path)
    {
        using var input=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(SiteVersion));WriteAtomic(path,input);
    }
}
