using System.Security.AccessControl;
using System.Security.Principal;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class SaveTests
{
    public static void Run()
    {
        const string label = "m02s14f037";
        string folder = Path.Combine(Tmp, "save", "deeper");

        Test("save name: creates the missing folder; then _2, _3", () =>
        {
            True(!Directory.Exists(folder), "folder missing at first");
            Equal(Path.Combine(folder, "IMG_4821_m02s14f037.png"), SaveTarget.Reserve(folder, "IMG_4821.MOV", label).Path);
            Equal(Path.Combine(folder, "IMG_4821_m02s14f037_2.png"), SaveTarget.Reserve(folder, "IMG_4821.MOV", label).Path);
            Equal(Path.Combine(folder, "IMG_4821_m02s14f037_3.png"), SaveTarget.Reserve(folder, @"C:\clips\IMG_4821.MOV", label).Path);
        });
        Test("save name: an existing picture is never touched", () =>
        {
            string old = NewFile(folder, "KEEP_m02s14f037.png", "picture");
            Equal("KEEP_m02s14f037_2.png", Path.GetFileName(SaveTarget.Reserve(folder, "KEEP.MOV", label).Path));
            Equal("picture", File.ReadAllText(old));
        });
        Test("save name: 40 saves at the same moment get 40 different files", () =>
        {
            var paths = new string?[40];
            Parallel.For(0, paths.Length, i => paths[i] = SaveTarget.Reserve(folder, "RUSH.MOV", label).Path);
            True(paths.All(p => p != null && File.Exists(p)), "all reserved");
            Equal(40, paths.Distinct().Count());
        });
        Test("save name: a cancelled reservation leaves nothing and frees the name", () =>
        {
            var first = SaveTarget.Reserve(folder, "CANCEL.MOV", label);
            first.Cancel();
            True(!File.Exists(first.Path), "file removed");
            Equal(first.Path, SaveTarget.Reserve(folder, "CANCEL.MOV", label).Path);
        });
        Test("save name: illegal characters, odd and very long names", () =>
        {
            Equal("a_b_c_d_m02s14f037.png", SaveTarget.FileName("a:b?c/d.mov", label, 1));
            Equal("my.holiday_m02s14f037.png", SaveTarget.FileName("my.holiday.mov", label, 1));
            Equal("video_m02s14f037.png", SaveTarget.FileName("", label, 1));
            Equal(".mov_m02s14f037.png", SaveTarget.FileName(".mov", label, 1));
            Equal("çĞ 日本_m02s14f037.png", SaveTarget.FileName("çĞ 日本.mov", label, 1));
            Equal(255, SaveTarget.FileName(new string('x', 250) + ".mov", label, 12).Length);
            True(File.Exists(SaveTarget.Reserve(folder, new string('x', 250) + ".mov", label).Path), "long name can be created");
        });
        Test("save name: HDR pictures end in _hdr, after the number", () =>
        {
            Equal("IMG_4821_m02s14f037_hdr.png", SaveTarget.FileName("IMG_4821.MOV", label, 1, SaveTarget.HdrSuffix));
            Equal("IMG_4821_m02s14f037_3_hdr.png", SaveTarget.FileName("IMG_4821.MOV", label, 3, SaveTarget.HdrSuffix));
            Equal(255, SaveTarget.FileName(new string('x', 250) + ".mov", label, 12, SaveTarget.HdrSuffix).Length);
            string hdr = Path.Combine(Tmp, "save", "hdr-only");
            Equal(Path.Combine(hdr, "A_m02s14f037_hdr.png"), SaveTarget.Reserve(hdr, "A.MOV", label, SaveTarget.HdrSuffix).Path);
            Equal(Path.Combine(hdr, "A_m02s14f037_2_hdr.png"), SaveTarget.Reserve(hdr, "A.MOV", label, SaveTarget.HdrSuffix).Path);
            // The two kinds count on their own: a standard picture of the same frame is the first of its kind.
            Equal(Path.Combine(hdr, "A_m02s14f037.png"), SaveTarget.Reserve(hdr, "A.MOV", label).Path);
        });
        Test("save name: both pictures of one press get the same number", () =>
        {
            string standard = Path.Combine(Tmp, "save", "pair"), hdr = Path.Combine(standard, "HDR");
            (string?, string?) Pair(string a, string b) => SaveTarget.ReservePair(a, b, "B.MOV", label) is var (s, h) ? (s.Path, h.Path) : default;
            Equal((Path.Combine(standard, "B_m02s14f037.png"), Path.Combine(hdr, "B_m02s14f037_hdr.png")), Pair(standard, hdr));
            Equal((Path.Combine(standard, "B_m02s14f037_2.png"), Path.Combine(hdr, "B_m02s14f037_2_hdr.png")), Pair(standard, hdr));
            // Numbers taken on one side only are skipped on both: nothing is overwritten and the pair stays together.
            string three = NewFile(standard, "B_m02s14f037_3.png", "old"), four = NewFile(hdr, "B_m02s14f037_4_hdr.png", "old hdr");
            NewFile(standard, "B_m02s14f037_5.png", "old");
            Equal((Path.Combine(standard, "B_m02s14f037_6.png"), Path.Combine(hdr, "B_m02s14f037_6_hdr.png")), Pair(standard, hdr));
            Equal(("old", "old hdr"), (File.ReadAllText(three), File.ReadAllText(four)));
            Equal((5, 4), (Directory.GetFiles(standard).Length, Directory.GetFiles(hdr).Length), "nothing left behind by the numbers that were tried");
            // One folder for both works too.
            Equal((Path.Combine(standard, "B_m02s14f037_4.png"), Path.Combine(standard, "B_m02s14f037_4_hdr.png")), Pair(standard, standard));
        });
        Test("save name: 20 pairs at the same moment get 20 numbers, each the same in both folders", () =>
        {
            string standard = Path.Combine(Tmp, "save", "pairs"), hdr = Path.Combine(Tmp, "save", "pairs-hdr");
            var pairs = new (SaveReservation Standard, SaveReservation Hdr)[20];
            Parallel.For(0, pairs.Length, i => pairs[i] = SaveTarget.ReservePair(standard, hdr, "RUSH.MOV", label));
            True(pairs.All(p => File.Exists(p.Standard.Path) && File.Exists(p.Hdr.Path)), "all reserved");
            Equal(20, pairs.Select(p => p.Standard.Path).Distinct().Count());
            True(pairs.All(p => Path.GetFileNameWithoutExtension(p.Hdr.Path) == Path.GetFileNameWithoutExtension(p.Standard.Path) + "_hdr"), "same number in both names");
            Equal((20, 20), (Directory.GetFiles(standard).Length, Directory.GetFiles(hdr).Length), "no stray files");
        });
        Test("save name: when one folder of a pair cannot be used, the other picture is still reserved", () =>
        {
            string good = Path.Combine(Tmp, "save", "half"), aFile = NewFile(Directory.CreateDirectory(good).FullName, "not-a-folder");
            var (standard, hdr) = SaveTarget.ReservePair(aFile, good, "C.MOV", label);
            Equal((null, SaveFailure.FolderUnreachable, Path.Combine(good, "C_m02s14f037_hdr.png")), (standard.Path, standard.Problem!.Failure, hdr.Path));
            (standard, hdr) = SaveTarget.ReservePair(good, "", "C.MOV", label);
            Equal((Path.Combine(good, "C_m02s14f037.png"), null, SaveFailure.FolderUnreachable), (standard.Path, hdr.Path, hdr.Problem!.Failure));
        });
        Test("save failure: unreachable folders are a value, not an exception", () =>
        {
            char free = "QXYZWVU".First(c => !DriveInfo.GetDrives().Any(d => d.Name[0] == c));
            string aFile = NewFile(folder, "not-a-folder");
            foreach (string bad in new[] { $@"{free}:\pictures", aFile, "", "relative" })
            {
                var r = SaveTarget.Reserve(bad, "a.mov", label);
                Equal(null, r.Path, bad);
                Equal(new SaveProblem(SaveFailure.FolderUnreachable, "the save folder can't be found"), r.Problem, bad);
                True(r.Problem!.FolderIsTheCause, "offers Settings");
            }
        });
        Test("save failure: no permission (real access rule)", () =>
        {
            var dir = new DirectoryInfo(NewFolder("denied"));
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
            var security = dir.GetAccessControl();
            security.AddAccessRule(rule);
            dir.SetAccessControl(security);
            try
            {
                Equal(new SaveProblem(SaveFailure.NoPermission, "no permission to write to the save folder"),
                    SaveTarget.Reserve(dir.FullName, "a.mov", label).Problem);
            }
            finally
            {
                security.RemoveAccessRule(rule);
                dir.SetAccessControl(security);
            }
        });
        Test("save failure: disk full and anything else", () =>
        {
            Equal("the disk is full", SaveTarget.Describe(new IOException("", unchecked((int)0x80070070))).Reason);
            True(!SaveTarget.Describe(new IOException("", unchecked((int)0x80070070))).FolderIsTheCause, "folder is not the cause");
            Equal("the file could not be written", SaveTarget.Describe(new InvalidOperationException()).Reason);
        });
    }
}
