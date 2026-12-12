using System.Collections;

using Microsoft.AspNetCore.WebUtilities;

namespace Lottery.Integration.Test.Helpers;

public static class UrlHelpers
{
    public static string BuildQueryString(object obj)
    {
        var values = new Dictionary<string, string?>();

        foreach (var property in obj.GetType().GetProperties())
        {
            var value = property.GetValue(obj);

            if (value is null)
            {
                continue;
            }

            if (value is string str)
            {
                values[property.Name] = str;
                continue;
            }

            if (value is IEnumerable enumerable)
            {
                var index = 0;

                foreach (var item in enumerable)
                {
                    values[$"{property.Name}[{index}]"] = item?.ToString();
                    index++;
                }

                continue;
            }

            values[property.Name] = value.ToString();
        }

        return QueryHelpers.AddQueryString(string.Empty, values);
    }
}