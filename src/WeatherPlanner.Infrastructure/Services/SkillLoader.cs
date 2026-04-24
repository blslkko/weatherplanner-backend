using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using WeatherPlanner.Core.Interfaces;
using WeatherPlanner.Core.Models;

namespace WeatherPlanner.Infrastructure.Services;

public class SkillLoader : ISkillLoader, IDisposable
{
    private readonly ILogger<SkillLoader> _logger;
    private readonly string _skillsDirectory;
    private readonly ConcurrentDictionary<string, Skill> _skills = new();
    private readonly FileSystemWatcher _watcher;
    private readonly IDeserializer _yamlDeserializer;

    public event EventHandler<SkillChangedEventArgs>? SkillsChanged;

    public SkillLoader(ILogger<SkillLoader> logger, string skillsDirectory)
    {
        _logger = logger;
        _skillsDirectory = skillsDirectory;
        _yamlDeserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();

        _watcher = new FileSystemWatcher(_skillsDirectory, "SKILL.md")
        {
            IncludeSubdirectories = true,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _watcher.Deleted += OnFileChanged;

        LoadAllSkills().GetAwaiter().GetResult();
        _logger.LogInformation("SkillLoader initialized with {Count} skills", _skills.Count);
    }

    public Task<IEnumerable<Skill>> LoadAllSkillsAsync() => LoadAllSkills();

    private async Task<IEnumerable<Skill>> LoadAllSkills()
    {
        _skills.Clear();
        var directories = Directory.GetDirectories(_skillsDirectory, "*", SearchOption.AllDirectories);

        foreach (var dir in directories)
        {
            var skillFile = Path.Combine(dir, "SKILL.md");
            if (File.Exists(skillFile))
            {
                await LoadSkillFileAsync(skillFile);
            }
        }

        return _skills.Values;
    }

    private async Task LoadSkillFileAsync(string filePath)
    {
        try
        {
            var content = await File.ReadAllTextAsync(filePath);
            var skill = ParseSkillContent(filePath, content);
            _skills[skill.Name] = skill;
            _logger.LogInformation("Loaded skill: {Name}", skill.Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load skill from {FilePath}", filePath);
        }
    }

    private Skill ParseSkillContent(string filePath, string content)
    {
        var skill = new Skill
        {
            FilePath = filePath,
            LoadedAt = DateTime.UtcNow
        };

        // Parse YAML frontmatter
        var frontmatterMatch = Regex.Match(content, @"^---\s*\n(.*?)\n---", RegexOptions.Singleline);
        if (frontmatterMatch.Success)
        {
            var frontmatter = frontmatterMatch.Groups[1].Value;
            try
            {
                var yamlObj = _yamlDeserializer.Deserialize<Dictionary<string, object>>(frontmatter);
                if (yamlObj != null)
                {
                    skill.Name = yamlObj.TryGetValue("name", out var name) ? name?.ToString() ?? "" : Path.GetDirectoryName(filePath)?.Split(Path.DirectorySeparatorChar).Last() ?? "";
                    skill.Description = yamlObj.TryGetValue("description", out var desc) ? desc?.ToString() ?? "" : "";

                    if (yamlObj.TryGetValue("triggers", out var triggers) && triggers is List<object> triggerList)
                    {
                        skill.Triggers = triggerList.Select(t => t.ToString() ?? "").ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse frontmatter for {FilePath}", filePath);
            }
        }

        // Content is everything after frontmatter
        skill.Content = Regex.Replace(content, @"^---\s*\n.*?\n---\s*\n", "", RegexOptions.Singleline).Trim();

        if (string.IsNullOrEmpty(skill.Name))
        {
            skill.Name = Path.GetDirectoryName(filePath)?.Split(Path.DirectorySeparatorChar).Last() ?? "unknown";
        }

        return skill;
    }

    public Task<Skill?> GetSkillByNameAsync(string name)
    {
        _skills.TryGetValue(name, out var skill);
        return Task.FromResult(skill);
    }

    public Task<IEnumerable<Skill>> GetRelevantSkillsAsync(string query)
    {
        var queryLower = query.ToLowerInvariant();
        var relevant = _skills.Values
            .Where(s => s.Triggers.Any(t => queryLower.Contains(t.ToLowerInvariant())) ||
                        s.Description.ToLowerInvariant().Contains(queryLower))
            .ToList();

        if (!relevant.Any())
        {
            // If no specific match, return all skills
            relevant = _skills.Values.ToList();
        }

        return Task.FromResult<IEnumerable<Skill>>(relevant);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        _logger.LogInformation("Skill file changed: {Path}, reloading...", e.FullPath);

        Task.Run(async () =>
        {
            await LoadSkillFileAsync(e.FullPath);
            var skillName = Path.GetDirectoryName(e.FullPath)?.Split(Path.DirectorySeparatorChar).Last() ?? "";
            SkillsChanged?.Invoke(this, new SkillChangedEventArgs
            {
                SkillName = skillName,
                ChangeType = e.ChangeType == WatcherChangeTypes.Deleted ? ChangeType.Removed :
                              _skills.ContainsKey(skillName) ? ChangeType.Modified : ChangeType.Added
            });
        });
    }

    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
    }
}