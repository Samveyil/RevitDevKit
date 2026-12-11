using RevitDevKit.Localization;
using System.Collections.Generic;

namespace RevitDevKit.ScriptApi
{
    public sealed class Sample
    {
        public string Title { get; set; }
        public string Code { get; set; }
    }

    // The examples of the Examples menu and the code of a new tab, in DevKit's language: English here, Russian in
    // Samples.Russian.cs. The two sets go in the same order with the same code, only the comments and texts differ.
    public static partial class Samples
    {
        public static string Starter => Language.IsRussian ? RussianStarter : EnglishStarter;

        public static IReadOnlyList<Sample> All => Language.IsRussian ? RussianSamples : EnglishSamples;

        private const string EnglishStarter =
@"// A short fragment: the add-in wraps it in a class itself.
// Doc, UIDoc, UIApp, App, ActiveView, Selection, S0, S1, S2 are available.
// So are Print() / Tx() / S() / All() / Instances() / Types() / Table() / Dump() / Compare() / Show()
// and the questions Pick() / Ask() / Confirm() / Choose(), and Progress() for long work.
// Run with F5 or Ctrl+Enter.

Print(""Document: "" + Doc.Title);
Print(""Path: "" + (Doc.PathName == """" ? ""<not saved>"" : Doc.PathName));

var walls = All<Wall>();
Print($""Walls in the model: {walls.Count}"");
";

        private static readonly Sample[] EnglishSamples =
        {
            new Sample
            {
                Title = "1. Hello, Revit",
                Code =
@"Print(""Revit "" + App.VersionNumber + "" build "" + App.VersionBuild);
Print(""Document: "" + Doc.Title);
Print(""User: "" + App.Username);
"
            },

            new Sample
            {
                Title = "2. Console.WriteLine and output levels",
                Code =
@"// A plain Console.WriteLine goes to the add-in's console too,
// so other libraries log here without any changes.
Console.WriteLine(""This is a plain Console.WriteLine"");
System.Diagnostics.Debug.WriteLine(""This is Debug.WriteLine (gray)"");

Ok(""Success is green"");
Warn(""A warning is yellow"");
Fail(""An error is red"");

for (int i = 1; i <= 5; i++)
    Console.WriteLine($""line {i} of 5"");
"
            },

            new Sample
            {
                Title = "3. Going through elements and a table",
                Code =
@"// All<type>() returns all the elements of the given class, for example All<FamilyInstance>().
// Instances(category) returns all the instances of the given category,
// for example Instances(BuiltInCategory.OST_Walls).
// Types(category) returns all the types of the given category, for example Types(BuiltInCategory.OST_Floors).
//
// A view's Id may be given as well, to take only the elements visible in that view:
// All<type>(viewId), Instances(viewId, category), Types(viewId, category).
// For example, All<Dimension>(ActiveView.Id) returns all the dimensions visible in the current view.
//
// All<type>() also has overloads that filter by category:
// All<type>(category) and All<type>(viewId, category).
// For example, All<FamilyInstance>(BuiltInCategory.OST_StructuralColumns)
// returns all the family instances of the Structural Columns category.
//
// An element or an ElementId in the output can be clicked: it is selected in Revit.
// Ctrl+click adds it to the selection; the console's context menu selects all of them at once.
var walls = All<Wall>();
Print($""Walls found: {walls.Count}"");
Print(walls.FirstOrDefault());

// Columns with headers: (""Header"", w => value). Without headers: Table(walls, w => w.Id, w => w.Name).
// Right-click the table in the console to open it in Excel or save it as CSV.
Table(walls,
    (""Id"", w => w.Id),
    (""Type"", w => w.Name),
    (""Length, ft"", w => Math.Round(w.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH).AsDouble(), 2)));

// The same straight to a file: ExportCsv(walls, ""Walls.csv"", ...) writes it to Documents,
// ExportCsv(walls, null, ...) opens it in Excel.
"
            },

            new Sample
            {
                Title = "4. Changing the model in a transaction",
                Code =
@"// The transaction is opened here, so keep the Auto-transaction checkbox off.
// Each Tx is one step in the Undo list. If the code inside throws, the whole step is rolled back.
var walls = All<Wall>();
if (walls.Count == 0) { Warn(""There are no walls in the model.""); return; }

// Several actions go in braces. If the code returns a value, Tx returns it too.
var marked = Tx(""Mark walls with a comment"", () =>
{
    var count = 0;
    foreach (var wall in walls)
        if (SetComment(wall, ""checked by a script"")) count++;
    return count;
});
Ok($""Walls updated: {marked}"");

// A single action needs no braces.
Tx(""Comment the first wall"", () => SetComment(walls[0], ""first wall""));

// A method without parameters can be passed by name.
Tx(""Clear the comment of the last wall"", ClearLast);

// For another document, pass it first. Auto transaction covers only the active document,
// so this is needed even with the checkbox on. Linked documents are read-only.
// var other = App.OpenDocumentFile(@""C:\Projects\Other.rvt"");
// Tx(other, ""Mark walls"", () => SetComment(other.ToElements<Wall>().First(), ""checked""));
// other.Save();
// other.Close(false);

bool SetComment(Element element, string text)
{
    var p = element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
    if (p == null || p.IsReadOnly) return false;
    p.Set(text);
    return true;
}

void ClearLast() => SetComment(walls[walls.Count - 1], """");
"
            },

            new Sample
            {
                Title = "5. Asking the user: Pick, Ask, Confirm, Choose",
                Code =
@"// The script asks the user while it runs. Esc or Cancel stops it quietly,
// so every answer below is a real one: no null checks needed.

// Picking in Revit: only doors can be selected. Doors selected before the run are already in.
var doors = PickMany<FamilyInstance>(BuiltInCategory.OST_Doors, ""Select doors and click Finish"");
if (doors.Count == 0) { Warn(""No doors selected.""); return; }

// A text and a number in a small window. A number takes a point or a comma.
var prefix = Ask(""Mark prefix"", ""D-"");
var start = Ask<int>(""Start from"", 1);

// Yes or No. No does not stop the script: it decides what to do itself.
if (!Confirm($""Renumber {doors.Count} doors from {prefix}{start}?""))
    return;

Tx(""Renumber doors"", () =>
{
    foreach (var door in doors.OrderBy(d => d.Id.GetValue()))
        door.get_Parameter(BuiltInParameter.ALL_MODEL_MARK).Set(prefix + start++);
});
Table(doors, (""Door"", d => d), (""Mark"", d => d.get_Parameter(BuiltInParameter.ALL_MODEL_MARK).AsString()));

// Other questions:
// var wall   = Pick<Wall>(""Select a wall"");
// var thick  = Pick<Wall>(""Select a thick wall"", w => w.Width.ToMillimeters() > 300);
// var point  = PickPoint(""Pick the insertion point"");
// var level  = Choose(""Level"", All<Level>(), l => l.Name);   — sorted by name, Level 2 before Level 10
// var lower  = Choose(""Level"", All<Level>().OrderBy(l => l.Elevation), l => l.Name, sort: false);   — your own order
// var types  = ChooseMany(""Wall types"", All<WallType>(), t => t.Name);
// var offset = Ask<double>(""Offset, mm"", 500);
"
            },

            new Sample
            {
                Title = "6. Long work: progress and Cancel",
                Code =
@"// Long work shows its progress in the status bar below: the text, the bar, the count, the time
// and a Cancel button. Cancel or Esc stops the script at its next Progress or CheckCancel, without an error;
// the auto-transaction is rolled back. A run from Repeat Last, with Script Editor closed, has no bar.
// Here Sleep stands in for real work, so the bar and Cancel can be seen on an empty project.
var sleep = new Action<int>(System.Threading.Thread.Sleep);

// 1. Over a list: one step per item.
var numbers = Enumerable.Range(1, 50).ToList();
long sum = 0;
Progress(""Summing squares"", numbers, n =>
{
    sleep(100);
    sum += n * n;
});
Print($""Sum of squares: {sum}"");

// 2. A number of times, with the index from 0.
var primes = 0;
Progress(""Looking for primes"", 100, i =>
{
    sleep(50);
    var n = i + 2;
    if (Enumerable.Range(2, (int)Math.Sqrt(n) - 1).All(d => n % d != 0)) primes++;
});
Print($""Primes up to 101: {primes}"");

// 3. With the item at work in the text, for long steps such as exporting views.
Progress(Enumerable.Range(1, 30), n => $""Number {n}: factorial"", n =>
{
    sleep(150);
    var factorial = Enumerable.Range(1, n).Aggregate(1.0, (a, b) => a * b);
});

// 4. One long call that reports nothing, such as Doc.Export: a moving bar without a count, and the time.
// Cancel pressed during it stops the script once the call returns.
Progress(""Exporting to IFC (imitation)"");
sleep(5000);

// 5. The console fills while the script works, not only at the end.
Progress(""Printing as it goes"", 40, i =>
{
    sleep(100);
    Print($""Line {i + 1}: {Math.Pow(2, i % 20):N0}"");
});

Ok(""All parts done"");

// Without a Progress loop:
// Progress(i + 1, total, ""Saving"");   - step i + 1 of total, for a loop of your own (while, recursion)
// CheckCancel();                        - only stops if cancelled: in long work inside a step, such as thousands of faces
"
            },

            new Sample
            {
                Title = "7. Parameters of the selected elements",
                Code =
@"// S0 returns the first selected element, S1 the second, S2 the third.
// For an element by index use S(i), where i is the element's index starting from 0.
if (Selection.Count == 0) { Warn(""Nothing is selected in the model.""); return; }

// ""-"" is a parameter without a value; ""-empty-"" is an empty string.
// A value that names an element (a level, a type) ends with its id: click it to select the element.
// Right-click the parameters in the console to open them in Excel.
foreach (var element in Selection)
    Dump(element);

// Other options:
// Dump(S0);         — one selected element
// Dump(S0, true);   — with the type's parameters
"
            },

            new Sample
            {
                Title = "8. Comparing the parameters of elements",
                Code =
@"// Select two to five elements in the model: only the parameters with different values are shown.
// Only the parameters visible in the Properties palette are compared.
// ""-none-"" (in orange): the element has no such parameter; ""-"": a parameter without a value; ""-empty-"": an empty string.
if (Selection.Count < 2) { Warn(""Select at least two elements in the model.""); return; }

Compare(Selection);

// Other options:
// Compare(S0, S1);            — two given elements
// Compare(S0, S1, S2);        — up to five elements, separated by commas
// Compare(Selection, true);   — with the types' parameters
"
            },

            new Sample
            {
                Title = "9. Showing geometry in the views",
                Code =
@"// Show(...) draws over the model without creating anything in it. Select a wall or any element.
// What is drawn stays until the next run; to clear it earlier, ClearShown() or the button on the pane.
if (Selection.Count == 0) { Warn(""Select an element.""); return; }

var element = S0;
Show(element);                                    // all the geometry: faces see-through, edges as lines
Show(element.get_BoundingBox(null), Orange);      // the bounding box
Show(element.Location, Red, ""location"");          // the location point or line

if (element is Wall wall)
{
    var side = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior).FirstOrDefault();
    if (side != null) Show(wall.GetGeometryObjectFromReference(side), Green, ""exterior face"");
}

Show(XYZ.Zero, Purple, ""origin"");
"
            },

            new Sample
            {
                Title = "10. A complete IExternalCommand",
                Code =
@"// When the code declares a class, the add-in compiles the file as it is.
using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

[Transaction(TransactionMode.Manual)]
public class MyCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument.Document;

        Console.WriteLine(""The command runs the way Revit runs it."");
        Console.WriteLine(""Document: "" + doc.Title);

        using (var t = new Transaction(doc, ""Demo""))
        {
            t.Start();
            // ... changes to the model ...
            t.Commit();
        }

        return Result.Succeeded;
    }
}
"
            },

            new Sample
            {
                Title = "11. A class of your own with a Main method",
                Code =
@"using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

// The method's parameters are filled by their type: UIApplication, UIDocument,
// Document, Application, ExternalCommandData.
public class Report
{
    public void Main(Document doc, UIApplication uiapp)
    {
        Console.WriteLine(""Document: "" + doc.Title);
        Console.WriteLine(""Version: "" + uiapp.Application.VersionNumber);

        var categories = new FilteredElementCollector(doc)
            .WhereElementIsNotElementType()
            .Where(e => e.Category != null)
            .GroupBy(e => e.Category.Name)
            .OrderByDescending(g => g.Count());

        foreach (var group in categories.Take(15))
            Console.WriteLine(group.Key.PadRight(40) + group.Count());
    }
}
"
            },

            new Sample
            {
                Title = "12. Referencing an external library with #r",
                Code =
@"// The #r directive adds a reference to an assembly: by name or by full path.
#r ""System.Xml""
#r ""System.Xml.Linq""

using System.Xml.Linq;

var xml = new XElement(""model"",
    new XElement(""title"", Doc.Title),
    new XElement(""walls"", All<Wall>().Count));

Print(xml.ToString());
"
            }
        };
    }
}
