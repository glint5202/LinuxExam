using System;
using System.Linq;
using LinuxExam;

public static class PermissionsAcceptance
{
    private static string RunCommand(Scene scene, string command, int status = 0)
    {
        string output = Shell.Run(scene, command);
        if (scene.ExitCode != status)
            throw new InvalidOperationException(command + ": expected status " + status + ", got " + scene.ExitCode + ": " + output);
        return output;
    }

    private static void Mode(Scene scene, string path, string expected)
    {
        Node node = scene.Files[path];
        if (Node.ModeText(node.EffectiveMode) != expected)
            throw new InvalidOperationException(path + ": expected mode " + expected + ", got " + Node.ModeText(node.EffectiveMode));
    }

    private static void Listing(Scene scene, string path, string permissions)
    {
        string output = RunCommand(scene, "ls -ld -- " + path);
        if (!output.StartsWith(permissions + " ", StringComparison.Ordinal))
            throw new InvalidOperationException(path + ": expected permissions " + permissions + ", got " + output);
    }

    public static void Run()
    {
        var scene = new Scene();
        RunCommand(scene, "mkdir -p tree/nested; echo 'echo executed' > tree/run.sh; touch tree/nested/file tree/.hidden");
        Listing(scene, "/", "drwxr-xr-x");
        Listing(scene, "tree/run.sh", "-rw-r--r--");

        string[] modes = { "777", "640", "u+x,g+w,o=", "4755", "000", "a+rX" };
        string[] displays = { "-rwxrwxrwx", "-rw-r-----", "-rwxrw----", "-rwsr-xr-x", "----------", "-r--r--r--" };
        for (int i = 0; i < modes.Length; i++)
        {
            RunCommand(scene, "chmod " + modes[i] + " tree/run.sh");
            Listing(scene, "tree/run.sh", displays[i]);
        }
        RunCommand(scene, "chmod u+w+x,g=u,o=g tree/run.sh");
        Mode(scene, "/tree/run.sh", "0777");
        RunCommand(scene, "chmod -x tree/run.sh");
        Mode(scene, "/tree/run.sh", "0666");
        RunCommand(scene, "chmod +w tree/run.sh; chmod -w tree/run.sh");
        Mode(scene, "/tree/run.sh", "0466");
        RunCommand(scene, "chmod 7644 tree/run.sh; chmod 1755 tree");
        Listing(scene, "tree/run.sh", "-rwSr-Sr-T");
        Listing(scene, "tree", "drwxr-xr-t");
        RunCommand(scene, "chmod u=ry tree/run.sh tree/nested/file", 1);
        Mode(scene, "/tree/run.sh", "7644");
        RunCommand(scene, "chmod -R u=rwX,go= tree");
        Mode(scene, "/tree", "0700");
        Mode(scene, "/tree/nested", "0700");
        Mode(scene, "/tree/nested/file", "0600");
        Mode(scene, "/tree/.hidden", "0600");
        RunCommand(scene, "chmod 600 tree/run.sh tree/nested/file");
        RunCommand(scene, "touch -- -dash; chmod 711 -- -dash");
        Mode(scene, "/-dash", "0711");
        RunCommand(scene, "chmod 600 absent tree/.hidden", 1);
        Mode(scene, "/tree/.hidden", "0600");
        RunCommand(scene, "chmod 400 public-mode > public-mode");
        Mode(scene, "/public-mode", "0400");

        RunCommand(scene, "chmod 061 tree/run.sh");
        RunCommand(scene, "test -e tree/run.sh");
        RunCommand(scene, "[ -r tree/run.sh ]", 1);
        RunCommand(scene, "test -w tree/run.sh", 1);
        RunCommand(scene, "test -x tree/run.sh", 1);
        RunCommand(scene, "cat tree/run.sh", 1);
        RunCommand(scene, "cat < tree/run.sh", 1);
        RunCommand(scene, "echo denied > tree/run.sh", 1);
        RunCommand(scene, "bash tree/run.sh", 1);
        RunCommand(scene, "./tree/run.sh", 126);
        RunCommand(scene, "./tree/absent.sh", 127);
        RunCommand(scene, "cp tree/run.sh copy", 1);
        RunCommand(scene, "tar -cf archive.tar tree/run.sh", 1);
        if (Shell.Complete(scene, "./tree/ru", 9).Candidates.Any())
            throw new InvalidOperationException("Execution completion exposed a file without owner execute permission.");
        RunCommand(scene, "chmod u=r tree/run.sh; bash tree/run.sh");
        RunCommand(scene, "./tree/run.sh", 126);
        RunCommand(scene, "chmod u+x tree/run.sh");
        if (RunCommand(scene, "./tree/run.sh") != "executed") throw new InvalidOperationException("Executable script did not run.");
        RunCommand(scene, "chmod u=x tree/run.sh");
        RunCommand(scene, "test -x tree/run.sh");
        RunCommand(scene, "./tree/run.sh", 126);
        RunCommand(scene, "chmod 751 tree/run.sh");
        RunCommand(scene, "echo 'echo updated' > tree/run.sh");
        Mode(scene, "/tree/run.sh", "0751");

        RunCommand(scene, "touch public; chmod 600 tree");
        if (!RunCommand(scene, "ls tree").Contains("run.sh")) throw new InvalidOperationException("Readable directory did not list names.");
        RunCommand(scene, "ls -l tree", 1);
        RunCommand(scene, "cat tree/run.sh", 1);
        RunCommand(scene, "./tree/run.sh", 126);
        RunCommand(scene, "cat tree/../public", 1);
        RunCommand(scene, "echo denied > tree/../public", 1);
        RunCommand(scene, "cd tree", 1);
        RunCommand(scene, "test -e tree/run.sh", 1);
        RunCommand(scene, "chmod 700 tree/run.sh", 1);
        RunCommand(scene, "rm -rf tree", 1);
        RunCommand(scene, "chmod 500 tree");
        RunCommand(scene, "cat tree/run.sh");
        RunCommand(scene, "touch tree/new", 1);
        RunCommand(scene, "mv tree/run.sh moved", 1);
        RunCommand(scene, "rm tree/run.sh", 1);
        RunCommand(scene, "echo '# edited' >> tree/run.sh");
        RunCommand(scene, "chmod 501 tree; cp -p tree/run.sh copied; tar -cf archive.tar tree; mkdir unpacked; tar -xf archive.tar -C unpacked");
        Mode(scene, "/copied", "0751");
        Mode(scene, "/unpacked/tree", "0501");
        Mode(scene, "/unpacked/tree/run.sh", "0751");
        RunCommand(scene, "chmod 000 archive.tar; tar -tf archive.tar", 1);
        RunCommand(scene, "chmod 700 tree; chmod 000 tree/run.sh; mv tree/run.sh moved");
        Mode(scene, "/moved", "0000");
        RunCommand(scene, "rm moved");

        RunCommand(scene, "chmod 440 copied; vim copied");
        Shell.Keys(scene, ":wq!<Enter>");
        if (scene.Mode != "vim") throw new InvalidOperationException("Vim unexpectedly wrote a read-only file.");
        Mode(scene, "/copied", "0440");
        Shell.Keys(scene, ":q!<Enter>");

        var oldFile = Json.Parse<Node>("{\"Dir\":false,\"Executable\":true}");
        var modernFile = Json.Parse<Node>("{\"Mode\":\"061\",\"Executable\":true}");
        if (!oldFile.Executable || oldFile.EffectiveMode != 0x1ed || modernFile.Executable)
            throw new InvalidOperationException("Legacy executable fallback or explicit mode precedence changed.");
        var cloned = Json.Clone(scene);
        Mode(cloned, "/unpacked/tree", "0501");
        Mode(cloned, "/unpacked/tree/run.sh", "0751");

        RunCommand(scene, "mkdir -p source default-tar preserved-tar; touch source/entry source/special old-cp mode.tar");
        RunCommand(scene, "chmod 777 source source/entry; chmod 4777 source/special; chmod 600 old-cp; chmod 660 mode.tar");
        RunCommand(scene, "cp -r source default-cp; cp -a source archive-cp; cp -p source/entry preserve-cp");
        Mode(scene, "/default-cp", "0755");
        Mode(scene, "/default-cp/entry", "0755");
        Mode(scene, "/default-cp/special", "0755");
        Mode(scene, "/archive-cp", "0777");
        Mode(scene, "/archive-cp/special", "4777");
        Mode(scene, "/preserve-cp", "0777");
        RunCommand(scene, "cp source/entry old-cp");
        Mode(scene, "/old-cp", "0600");
        RunCommand(scene, "cp -p source/entry old-cp");
        Mode(scene, "/old-cp", "0777");
        RunCommand(scene, "chmod 400 old-cp; cp source/entry old-cp", 1);
        Mode(scene, "/old-cp", "0400");
        RunCommand(scene, "cp -f source/entry old-cp");
        Mode(scene, "/old-cp", "0755");
        RunCommand(scene, "tar -cf mode.tar source; mkdir default-tar/source; touch default-tar/source/entry; chmod 400 default-tar/source/entry");
        Mode(scene, "/mode.tar", "0660");
        RunCommand(scene, "tar -xf mode.tar -C default-tar; tar -xpf mode.tar -C preserved-tar");
        Mode(scene, "/default-tar/source", "0755");
        Mode(scene, "/default-tar/source/entry", "0755");
        Mode(scene, "/default-tar/source/special", "0755");
        Mode(scene, "/preserved-tar/source", "0777");
        Mode(scene, "/preserved-tar/source/special", "4777");
        RunCommand(scene, "chmod 400 mode.tar; tar -cf mode.tar source", 1);
        Mode(scene, "/mode.tar", "0400");
    }
}
