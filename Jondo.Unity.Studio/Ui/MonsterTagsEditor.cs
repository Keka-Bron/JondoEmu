using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Jondo.Unity.Studio.Data;

namespace Jondo.Unity.Studio.Ui
{
    internal sealed class MonsterTagsEditor : StackPanel
    {
        private readonly List<string> _ids;
        private readonly IReadOnlyList<MonsterSummary> _monsters;
        private readonly Dictionary<int, MonsterSummary> _byId;
        private readonly Action<string> _changed;
        private readonly bool _editable, _allowDuplicates;
        private readonly WrapPanel _tags = new WrapPanel();
        public AutoCompleteBox? Search { get; private set; }

        public MonsterTagsEditor(string value, bool editable, IReadOnlyList<MonsterSummary> monsters,
            Action<string> changed, bool allowDuplicates = false)
        {
            _ids = value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            _monsters = monsters;
            _byId = monsters.GroupBy(monster => monster.Id).ToDictionary(group => group.Key, group => group.First());
            _changed = changed;
            _editable = editable;
            _allowDuplicates = allowDuplicates;
            Spacing = 4;
            Render();
        }

        private void Update()
        {
            _changed(string.Join(", ", _ids));
            Render();
        }

        private void Render()
        {
            Children.Clear();
            _tags.Children.Clear();
            for (int i = 0; i < _ids.Count; i++)
            {
                int index = i;
                string id = _ids[i];
                string name = int.TryParse(id, out int number) && _byId.TryGetValue(number, out var monster)
                    ? monster.Name : "";
                var tag = new Button
                {
                    Content = (name.Length > 0 ? $"{name} · {id}" : id) + (_editable ? "  ×" : ""),
                    IsEnabled = _editable,
                    Margin = new Thickness(0, 0, 4, 4),
                    Padding = new Thickness(8, 3),
                };
                tag.Click += (_, _) => { _ids.RemoveAt(index); Update(); };
                _tags.Children.Add(tag);
            }
            Children.Add(_tags);
            if (!_editable) return;
            var selected = _ids.ToHashSet(StringComparer.Ordinal);
            Search = Picker.Of(_monsters.Where(monster => _allowDuplicates || !selected.Contains(monster.Id.ToString())),
                monster => monster.Name, monster => monster.Id, Words.T("dungeon.rosterMonsterSearch"),
                monster => { _ids.Add(monster.Id.ToString()); Update(); }, double.NaN);
            Search.Name = "RosterMonsterSearch";
            Children.Add(Picker.WithManualId(Search, "MonsterAddId", Words.T("dungeon.addMonsterId"),
                id => _allowDuplicates || !_ids.Contains(id.ToString()),
                id => { _ids.Add(id.ToString()); Update(); }));
        }
    }
}
