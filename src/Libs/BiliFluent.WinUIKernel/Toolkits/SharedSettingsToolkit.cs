// Copyright (c) Richasy. All rights reserved.
// Licensed under the MIT License.

using System.Globalization;
using Windows.Storage;

namespace Richasy.WinUIKernel.Share.Toolkits;

/// <summary>
/// Settings toolkit.
/// </summary>
public class SharedSettingsToolkit : ISettingsToolkit
{
    /// <inheritdoc/>
    public bool IsSettingKeyExist(string settingName)
        => GetSettingContainer().Values.ContainsKey(settingName);

    /// <inheritdoc/>
    public T ReadLocalSetting<T>(string settingName, T defaultValue)
    {
        var settingContainer = GetSettingContainer();

        if (IsSettingKeyExist(settingName))
        {
            return ConvertStoredValue(settingContainer.Values[settingName], defaultValue);
        }
        else
        {
            WriteLocalSetting(settingName, defaultValue);
            return defaultValue;
        }
    }

    internal static T ConvertStoredValue<T>(object? rawValue, T defaultValue)
    {
        if (rawValue is null)
        {
            return defaultValue;
        }

        if (defaultValue is Enum)
        {
            var tempValue = rawValue.ToString();
            var isParsed = Enum.TryParse(typeof(T), tempValue, out var result);
            return !isParsed ? defaultValue : (T)result!;
        }

        if (rawValue is T typed)
        {
            return typed;
        }

        try
        {
            var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (targetType == typeof(int))
            {
                var numeric = Convert.ToDouble(rawValue, CultureInfo.InvariantCulture);
                if (!double.IsFinite(numeric))
                {
                    return defaultValue;
                }

                var rounded = Math.Round(numeric, MidpointRounding.AwayFromZero);
                if (rounded < int.MinValue || rounded > int.MaxValue)
                {
                    return defaultValue;
                }

                return (T)(object)(int)rounded;
            }

            if (targetType == typeof(long))
            {
                var numeric = Convert.ToDouble(rawValue, CultureInfo.InvariantCulture);
                if (!double.IsFinite(numeric) || numeric < long.MinValue || numeric > long.MaxValue)
                {
                    return defaultValue;
                }

                return (T)(object)(long)Math.Round(numeric, MidpointRounding.AwayFromZero);
            }

            if (targetType == typeof(double) || targetType == typeof(float))
            {
                var converted = Convert.ChangeType(rawValue, targetType, CultureInfo.InvariantCulture);
                if (converted is double d && !double.IsFinite(d))
                {
                    return defaultValue;
                }

                if (converted is float f && !float.IsFinite(f))
                {
                    return defaultValue;
                }

                return (T)converted;
            }

            if (targetType == typeof(bool) && rawValue is string boolText && bool.TryParse(boolText, out var parsedBool))
            {
                return (T)(object)parsedBool;
            }

            if (targetType == typeof(string))
            {
                return (T)(object)(rawValue.ToString() ?? string.Empty);
            }

            return (T)Convert.ChangeType(rawValue, targetType, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return defaultValue;
        }
    }

    /// <inheritdoc/>
    public void WriteLocalSetting<T>(string settingName, T value)
    {
        var settingContainer = GetSettingContainer();
        settingContainer.Values[settingName] = value is Enum ? value.ToString() : value;
    }

    /// <inheritdoc/>
    public void DeleteLocalSetting(string settingName)
    {
        var settingContainer = GetSettingContainer();

        if (IsSettingKeyExist(settingName))
        {
            settingContainer.Values.Remove(settingName);
        }
    }

    /// <summary>
    /// Get the setting container.
    /// </summary>
    /// <returns><see cref="ApplicationDataContainer"/>.</returns>
    protected virtual Microsoft.Windows.Storage.ApplicationDataContainer GetSettingContainer()
        => Microsoft.Windows.Storage.ApplicationData.GetDefault().LocalSettings;
}
