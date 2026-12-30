using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Two legs that a board slides through: a monitor riser, or a small shelf.</summary>
public sealed class ShelfLegsMaker : SlowMaker
{
    readonly ComboBox _board, _look, _what;
    readonly CheckBox _own;
    readonly List<UIElement> _size = [], _legRows = [], _length = [];
    int _pieces = -1;

    public ShelfLegsMaker(IMakerHost host) : base(host)
    {
        _board = Choose(ShelfLegs.Boards.Select(b => (b.Text, b.Tag)).ToArray());
        _look = Choose(ShelfLegs.Looks);
        _own = Check("Print the board too", false, "In pieces that lock together, with planks and wood grain on top");
        _what = Choose(("Two legs", "2"), ("One leg", "1"));
    }

    public override string WindowTitle => "Monitor riser";
    public override string Heading => "Monitor riser";
    public override string? SecondHeadLabel => "Wood grain from";
    public override bool TwoColors => base.TwoColors && Piece > 0;
    public override string HeaderNote =>
        "Legs with a slot that any board slides through: a riser for a monitor, or a shelf for a desk or a counter. Use a board from the store, cut as long as you like, or print one in pieces.";

    public override void AddRows()
    {
        Row("Board", _board);
        _size.AddRange([.. Num("Board thickness", "thick", 19, 3, 45, 0.1, "0.0"), .. Num("Board depth", "deep", 184, 60, 245, 0.5, "0.0")]);
        Row("", _own);
        _length.AddRange(Num("Board length", "long", 480, 240, 1200, 10));
        Num("Shelf height", "high", 125, 60, 256);
        Row("Legs", _look);
        Num("Leg width", "wide", 25, 15, 60);
        Num("Frame", "frame", 7, 4, 16, 0.5, "0.0");
        Num("Room for the board", "play", 0.5, 0, 2, 0.1, "0.0");
        Row("Print", _what);
        OnChanged();
    }

    /// <summary>The board's piece picked to print, from 1, or 0 for legs.</summary>
    int Piece => SizeOf(_what) is ['b', .. var n] ? int.Parse(n, Inv) : 0;

    public override void OnChanged()
    {
        if (_length.Count == 0) return;
        var own = _own.IsChecked == true;
        ShowRows(_size, SizeOf(_board).Length == 0);
        ShowRows(_length, own);
        // The pieces to choose from follow the length.
        var pieces = own ? ShelfLegs.Pieces(N("long")) : 0;
        if (pieces == _pieces) return;
        _pieces = pieces;
        while (_what.Items.Count > 2 + pieces)
        {
            if (_what.SelectedIndex == _what.Items.Count - 1) _what.SelectedIndex = 0;
            _what.Items.RemoveAt(_what.Items.Count - 1);
        }
        for (var i = 1; i <= pieces; i++)
        {
            if (_what.Items.Count < 2 + i) _what.Items.Add(new ComboBoxItem { Tag = $"b{i}" });
            ((ComboBoxItem)_what.Items[1 + i]).Content = $"Board, piece {i} of {pieces}";
        }
    }

    protected override Func<Built> Job()
    {
        var store = ShelfLegs.Boards.First(b => b.Tag == SizeOf(_board));
        var (thick, deep) = store.Tag.Length == 0 ? (N("thick"), N("deep")) : (store.Thick, store.Deep);
        var (piece, length) = (Piece, N("long"));
        var pieces = _own.IsChecked == true ? ShelfLegs.Pieces(length) : 0;
        var plan = pieces > 0 ? $" The whole riser is {pieces} board piece{(pieces == 1 ? "" : "s")} and {pieces + 1} legs: one near each end{(pieces > 1 ? ", and one round every joint" : "")}." : "";
        if (piece > 0)
        {
            var board = new ShelfLegs.Board(length, deep, thick, piece - 1, TwoColors);
            return () => new(ShelfLegs.MakeBoard(board), $"Piece {piece} of {pieces}, {length / pieces:0} mm long.{plan} Push the dovetails together from above, then slide the legs on. Wood filament looks best; PETG holds a monitor longest without sagging.");
        }
        var count = SizeOf(_what) == "2" ? 2 : 1;
        var spec = new ShelfLegs.Spec(thick, deep, N("high"), SizeOf(_look), N("wide"), N("frame"), N("play"), count);
        return () =>
        {
            var made = ShelfLegs.Make(spec);
            var fits = made.Count < count ? " Only one fits the bed at this height: print it twice." : "";
            return new(made.Parts, $"{made.Under:0} mm of room under the shelf's frame. Each leg is {made.Across:0} × {made.Tall:0} mm.{fits}{plan} {(pieces > 0 ? "" : "Measure your board first. ")}Try the shelf with something light before the monitor goes on.");
        };
    }

    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => p =>
    {
        Generators.Set(p, "wall_loops", "3");
        Generators.Set(p, "sparse_infill_density", "15%");
        Generators.Set(p, "enable_support", "0");
    };

    public override string TitleFor() => Piece > 0 ? $"Riser board {Piece} of {_pieces}" : $"Monitor riser {N("high"):0}";
}
