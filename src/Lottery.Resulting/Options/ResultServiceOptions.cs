namespace Lottery.Resulting.Configuration;

public class ResultServiceOptions
{
    public static readonly string Name = nameof(ResultServiceOptions);
    /// <summary>
    /// Whether or not pre-determined numbers are allowed to use during the resulting process. 
    /// Generally this is only allowed during development.
    /// </summary>
    public bool AllowManualResulting { get; set; }
}