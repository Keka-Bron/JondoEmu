using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Studio.Pages
{
    /// <summary>Reads and applies the editable fields of the current dialogue-choice JSON model.</summary>
    public static class DialogueChoiceParameters
    {
        private static readonly PropertyInfo[] EditableFields = typeof(DialogueChoice)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod != null
                            && property.Name != nameof(DialogueChoice.Reply)
                            && property.Name != nameof(DialogueChoice.Next)
                            && property.Name != nameof(DialogueChoice.ExtensionFields))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();

        public static PropertyInfo[] Fields() => (PropertyInfo[])EditableFields.Clone();

        public static string Format(PropertyInfo field, DialogueChoice choice)
        {
            object? value = field.GetValue(choice);
            return value is string text ? text : JsonSerializer.Serialize(value, field.PropertyType);
        }

        public static DialogueChoice Apply(DialogueChoice choice, Func<PropertyInfo, string> read)
        {
            var edited = choice.Leading(choice.Reply, choice.Next);
            foreach (var field in EditableFields)
            {
                string text = read(field);
                object? value;
                try
                {
                    value = field.PropertyType == typeof(string)
                        ? text
                        : JsonSerializer.Deserialize(text, field.PropertyType);
                    if (value == null || HasNull(value))
                        throw new FormatException("Null values are not allowed.");
                }
                catch (JsonException ex)
                {
                    throw new FormatException($"Invalid value for {field.Name}: {ex.Message}", ex);
                }
                catch (FormatException ex)
                {
                    throw new FormatException($"Invalid value for {field.Name}: {ex.Message}", ex);
                }
                catch (OverflowException ex)
                {
                    throw new FormatException($"Invalid value for {field.Name}: {ex.Message}", ex);
                }

                field.SetValue(edited, value);
            }

            if (edited.ParameterArgs.Count > edited.Parameters.Count)
                throw new FormatException("Invalid value for ParameterArgs: there are more argument lists than parameters.");
            if (edited.BuysCount < 1 || (edited.BuysItem == 0 && edited.BuysCount != 1))
                throw new FormatException("Invalid value for BuysCount: an item is required.");
            if (edited.TradeCount < 1 || (edited.Trades == 0 && edited.TradeCount != 1))
                throw new FormatException("Invalid value for TradeCount: an item is required.");
            if (edited.GivesCount < 1 || (edited.Gives == 0 && edited.GivesCount != 1))
                throw new FormatException("Invalid value for GivesCount: an item is required.");
            if (edited.HoldsCount < 1 || (edited.Holds == 0 && edited.HoldsCount != 1))
                throw new FormatException("Invalid value for HoldsCount: an item is required.");
            if (edited.TakesCount < 1 || (edited.Takes == 0 && edited.TakesAll.Count == 0 && edited.TakesCount != 1))
                throw new FormatException("Invalid value for TakesCount: an item is required.");
            return edited;
        }

        private static bool HasNull(object value)
        {
            if (value is string || value is not IEnumerable items) return false;
            foreach (object? item in items)
                if (item == null || HasNull(item)) return true;
            return false;
        }
    }
}
