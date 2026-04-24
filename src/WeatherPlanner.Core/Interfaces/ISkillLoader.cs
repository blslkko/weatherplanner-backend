using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Core.Interfaces;

public interface ISkillLoader
{
    Task<IEnumerable<Skill>> LoadAllSkillsAsync();
    Task<Skill?> GetSkillByNameAsync(string name);
    Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query);
    event EventHandler<SkillChangedEventArgs>? SkillsChanged;
}

public class SkillChangedEventArgs : EventArgs
{
    public string SkillName { get; set; } = string.Empty;
    public ChangeType ChangeType { get; set; }
}

public enum ChangeType { Added, Modified, Removed }