using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;
using Screenshots.Core.Pipeline;

namespace Screenshots.App.ViewModels;

/// <summary>One stage's row on the Settings page. Read-only: a new row is made for every refresh.</summary>
public sealed class StageRowViewModel
{
    public StageRowViewModel(StageProgress progress, ResourceLoader strings)
    {
        // Stage names come from resources, mapped by the stage's name; an unknown stage shows its own name.
        var name = strings.GetString("StageName_" + progress.Name);
        Name = name.Length > 0 ? name : progress.Name;

        IsAvailable = progress.IsAvailable;
        Maximum = System.Math.Max(progress.Total, 1);
        Value = progress.Done;

        // The check means every screenshot is done; with failures it stays off, the errors row explains why.
        ShowCheck = progress.IsAvailable && progress.Total > 0 && progress.Done == progress.Total;

        DetailText = progress.IsAvailable
            ? string.Format(CultureInfo.CurrentCulture, strings.GetString("StageProgressText"), progress.Done, progress.Total)
            : strings.GetString("StageUnavailableText");
    }

    public string Name { get; }

    /// <summary>False when the stage cannot run (no model): the bar is hidden and the text says what is missing.</summary>
    public bool IsAvailable { get; }

    public double Maximum { get; }

    /// <summary>Screenshots done in this stage.</summary>
    public double Value { get; }

    public bool ShowCheck { get; }

    /// <summary>"312 / 1,877", or what the stage needs when it is unavailable.</summary>
    public string DetailText { get; }
}
