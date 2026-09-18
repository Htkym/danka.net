using Danka.NET.Domain.Common;

namespace Danka.NET.Domain.Maps;

public readonly record struct MapRectangle(double X, double Y, double Width, double Height)
{
    public IReadOnlyList<DomainIssue> Validate(double canvasWidth, double canvasHeight)
    {
        var issues = new List<DomainIssue>();
        if (!double.IsFinite(canvasWidth) || canvasWidth <= 0) Add("MAP_CANVAS_WIDTH_INVALID", nameof(canvasWidth), "The canvas width must be finite and positive.");
        if (!double.IsFinite(canvasHeight) || canvasHeight <= 0) Add("MAP_CANVAS_HEIGHT_INVALID", nameof(canvasHeight), "The canvas height must be finite and positive.");
        if (!double.IsFinite(X)) Add("MAP_X_INVALID", nameof(X), "The X coordinate must be finite.");
        if (!double.IsFinite(Y)) Add("MAP_Y_INVALID", nameof(Y), "The Y coordinate must be finite.");
        if (!double.IsFinite(Width) || Width <= 0) Add("MAP_WIDTH_INVALID", nameof(Width), "The width must be finite and positive.");
        if (!double.IsFinite(Height) || Height <= 0) Add("MAP_HEIGHT_INVALID", nameof(Height), "The height must be finite and positive.");
        if (double.IsFinite(X) && X < 0) Add("MAP_X_OUTSIDE", nameof(X), "The X coordinate cannot be negative.");
        if (double.IsFinite(Y) && Y < 0) Add("MAP_Y_OUTSIDE", nameof(Y), "The Y coordinate cannot be negative.");

        var right = X + Width;
        var bottom = Y + Height;
        if (!double.IsFinite(right)) Add("MAP_RIGHT_OVERFLOW", nameof(Width), "The right coordinate is invalid.");
        if (!double.IsFinite(bottom)) Add("MAP_BOTTOM_OVERFLOW", nameof(Height), "The bottom coordinate is invalid.");
        if (double.IsFinite(right) && double.IsFinite(canvasWidth) && right > canvasWidth) Add("MAP_RIGHT_OUTSIDE", nameof(Width), "The rectangle exceeds the canvas width.");
        if (double.IsFinite(bottom) && double.IsFinite(canvasHeight) && bottom > canvasHeight) Add("MAP_BOTTOM_OUTSIDE", nameof(Height), "The rectangle exceeds the canvas height.");
        return issues;

        void Add(string code, string field, string message) => issues.Add(new DomainIssue(code, field, message));
    }
}
