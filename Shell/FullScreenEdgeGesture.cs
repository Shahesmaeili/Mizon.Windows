namespace Mizon.Windows.Shell;

internal struct FullScreenEdgeGesture
{
    private uint? _pointer;
    private double _startX;
    private double _startY;

    internal void Press(uint pointer, double x, double y)
    {
        if (_pointer.HasValue || y < 0 || y > 24)
            return;
        _pointer = pointer;
        _startX = x;
        _startY = y;
    }

    internal bool Move(uint pointer, double x, double y)
    {
        var down = y - _startY;
        if (_pointer != pointer || down < 24 || down <= Math.Abs(x - _startX))
            return false;
        Reset();
        return true;
    }

    internal void End(uint pointer)
    {
        if (_pointer == pointer)
            Reset();
    }

    internal void Reset() => _pointer = null;
}
