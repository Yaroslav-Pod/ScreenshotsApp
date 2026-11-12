namespace Screenshots.Core.Library;

/// <summary>Whether the text of a screenshot is available, and if not, why not.</summary>
public enum TextState
{
    /// <summary>The text recognition has not reached this screenshot yet; it will.</summary>
    NotReadYet,

    /// <summary>Text recognition is not installed, so nothing is read until a model is added.</summary>
    ModelMissing,

    /// <summary>Lines were recognized and stored.</summary>
    Read,

    /// <summary>The screenshot was read and contains no recognizable text.</summary>
    NoTextFound,

    /// <summary>Reading failed on every attempt.</summary>
    Failed,
}
