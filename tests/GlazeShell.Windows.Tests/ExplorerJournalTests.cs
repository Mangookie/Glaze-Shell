using GlazeShell.Windows.FileSystem;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GlazeShell.Windows.Tests;

[TestClass]
public sealed class ExplorerJournalTests
{
    [TestMethod]
    public void FolderCopyIncludesChildrenAndRefusesChangedUndo()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new ExplorerJournal();
            var source = root.CreateSubdirectory("original");
            var child = source.CreateSubdirectory("inside");
            var target = Path.Combine(root.FullName, "copy");
            File.WriteAllText(Path.Combine(child.FullName, "data"), "original");
            Assert.Throws<IOException>(() => journal.Transfer(source.FullName, Path.Combine(child.FullName, "recursive"), true));
            journal.Transfer(source.FullName, target, true);
            var file = Path.Combine(target, "inside", "data");
            Assert.AreEqual("original", File.ReadAllText(file));
            File.AppendAllText(file, " edited");
            Assert.Throws<IOException>(() => journal.Undo(0));
            Assert.Throws<IOException>(() => journal.Transfer(source.FullName, target, true));
            Assert.AreEqual("original edited", File.ReadAllText(file));
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public void ChildRejectsTraversal()
    {
        foreach (var name in new[] { "..", ".", "../outside", "bad." })
            Assert.Throws<ArgumentException>(() => ExplorerJournal.Child(Path.GetTempPath(), name));
    }

    [TestMethod]
    public void UndoPreservesChangedFilesAndOccupiedNames()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new ExplorerJournal();
            var source = Path.Combine(root.FullName, "a");
            var target = Path.Combine(root.FullName, "b");
            File.WriteAllText(source, "original");
            journal.Transfer(source, target, false);
            File.WriteAllText(source, "other");
            Assert.Throws<IOException>(() => journal.Undo(0));
            Assert.AreEqual("other", File.ReadAllText(source));
            File.Delete(source);
            journal.Undo(0);
            Assert.AreEqual("original", File.ReadAllText(source));
            journal.Transfer(source, target, true);
            File.AppendAllText(target, " edited");
            Assert.Throws<IOException>(() => journal.Undo(0));
            Assert.Throws<IOException>(() => journal.Transfer(source, target, true));
            Assert.AreEqual("original edited", File.ReadAllText(target));
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public void FolderUndoRequiresEmptyDirectory()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new ExplorerJournal();
            journal.CreateFolder(root.FullName, "dir");
            journal.Undo(0);
            Assert.IsNull(journal.UndoName);
            journal.CreateFolder(root.FullName, "dir");
            File.WriteAllText(Path.Combine(root.FullName, "dir", "notes"), "data");
            Assert.Throws<IOException>(() => journal.Undo(0));
        }
        finally { root.Delete(true); }
    }
}
