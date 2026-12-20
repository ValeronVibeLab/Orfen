using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orfen;

internal static class LaboratoryToolArgumentValidator
{
    public static IReadOnlyDictionary<string,JsonElement> CreateSchemas(IReadOnlyList<object> tools,bool allowLegacyPythonPath=false)
    {
        var schemas=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var tool in tools)
        {
            using var document=JsonDocument.Parse(JsonSerializer.Serialize(tool));
            var function=document.RootElement.GetProperty("function");
            var name=function.GetProperty("name").GetString()??throw new InvalidOperationException("Tool definition has no name.");
            schemas.Add(name,function.GetProperty("parameters").Clone());
        }
        if(allowLegacyPythonPath&&schemas.TryGetValue("python_environment",out var python))
        {
            var schema=JsonNode.Parse(python.GetRawText())!.AsObject();
            schema["properties"]!["path"]=new JsonObject{["type"]="string"};
            schemas["python_environment"]=JsonSerializer.SerializeToElement(schema);
        }
        return schemas;
    }

    public static string? Validate(string name,JsonElement arguments,IReadOnlyDictionary<string,JsonElement> schemas,MemoryModuleOptions? memory=null)
    {
        if(!schemas.TryGetValue(name,out var schema))return $"unknown tool '{name}'";
        if(arguments.ValueKind!=JsonValueKind.Object)return "arguments must be a JSON object";
        if(!schema.TryGetProperty("properties",out var properties)||properties.ValueKind!=JsonValueKind.Object)return null;

        if(schema.TryGetProperty("required",out var required)&&required.ValueKind==JsonValueKind.Array)
            foreach(var item in required.EnumerateArray())
                if(item.ValueKind==JsonValueKind.String&&!arguments.TryGetProperty(item.GetString()!,out _))return $"required property '{item.GetString()}' is missing";

        foreach(var property in arguments.EnumerateObject())
        {
            if(properties.TryGetProperty(property.Name,out var propertySchema))
            {
                var error=ValidateValue(property.Value,propertySchema,property.Name);
                if(error is not null)return error;
                continue;
            }
            if(schema.TryGetProperty("additionalProperties",out var additional))
            {
                if(additional.ValueKind==JsonValueKind.False)return $"unexpected property '{property.Name}'";
                if(additional.ValueKind==JsonValueKind.Object)
                {
                    var error=ValidateValue(property.Value,additional,property.Name);
                    if(error is not null)return error;
                }
            }
        }
        bool Has(string key)=>arguments.TryGetProperty(key,out _);
        if(name is "replace_text" or "apply_patch")
        {
            bool old=Has("old_text"),range=Has("start_line")||Has("end_line")||Has("expected_text");
            if(old==range)return "provide either old_text or start_line, end_line and expected_text";
            if(range&&(!Has("start_line")||!Has("end_line")||!Has("expected_text")))return "line replacement requires start_line, end_line and expected_text";
            if(range&&arguments.GetProperty("start_line").GetInt64()<1)return "start_line must be >= 1";
            if(range&&arguments.GetProperty("end_line").GetInt64()<arguments.GetProperty("start_line").GetInt64())return "end_line must be >= start_line";
            if(old&&string.IsNullOrEmpty(arguments.GetProperty("old_text").GetString()))return "old_text must not be empty";
        }
        if(name=="read_lines")
        {
            if(Has("path")==Has("result_id"))return "provide exactly one of path or result_id";
            if(Has("path")&&(Has("stream")||Has("offset_chars")||Has("max_chars")))return "stream, offset_chars and max_chars require result_id";
            if(Has("result_id")&&(Has("start_line")||Has("count")))return "start_line and count require path";
        }
        if(name=="memory_write")
        {
            string section=Has("section")?arguments.GetProperty("section").GetString()??"Project":"Project";
            var sections=(memory??new MemoryModuleOptions()).Sections;
            if(!sections.GetValueOrDefault(section))return "section is disabled or unknown";
            if(Has("field")&&arguments.GetProperty("field").GetString()=="id")return "id cannot be changed";
            if(!Has("text")&&(!Has("field")||!Has("value")))return "provide text or both field and value";
        }
        if(name=="history_search")
        {
            bool messages=Has("scope")&&arguments.GetProperty("scope").GetString()=="messages";
            bool recent=Has("recent")&&arguments.GetProperty("recent").GetBoolean();
            if(!messages&&!recent&&!Has("operation")&&(!Has("query")||string.IsNullOrWhiteSpace(arguments.GetProperty("query").GetString())))return "provide query, recent=true, or operation";
        }
        if(name=="python_environment")
        {
            string? action=arguments.GetProperty("action").GetString();
            if(action=="install"&&(!Has("packages")||arguments.GetProperty("packages").GetArrayLength()==0))return "install requires nonempty packages";
            if(action=="run"&&(!Has("arguments")||arguments.GetProperty("arguments").GetArrayLength()==0))return "run requires nonempty arguments";
        }
        foreach(string key in new[]{"start_line","count","max_chars","timeout_seconds","limit","depth"})
            if(Has(key)&&arguments.GetProperty(key).ValueKind==JsonValueKind.Number&&arguments.GetProperty(key).GetInt64()<1)return $"' {key}' must be positive".Replace("' ","'");
        foreach(string key in new[]{"offset","offset_chars"})
            if(Has(key)&&arguments.GetProperty(key).ValueKind==JsonValueKind.Number&&arguments.GetProperty(key).GetInt64()<0)return $"' {key}' must be nonnegative".Replace("' ","'");
        return null;
    }

    static string? ValidateValue(JsonElement value,JsonElement schema,string path)
    {
        if(schema.TryGetProperty("type",out var typeElement)&&typeElement.ValueKind==JsonValueKind.String)
        {
            var type=typeElement.GetString();
            var valid=type switch
            {
                "string"=>value.ValueKind==JsonValueKind.String,
                "integer"=>value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out _),
                "number"=>value.ValueKind==JsonValueKind.Number,
                "boolean"=>value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "array"=>value.ValueKind==JsonValueKind.Array,
                "object"=>value.ValueKind==JsonValueKind.Object,
                _=>true
            };
            if(!valid)return $"'{path}' must be {type}";
        }

        if(schema.TryGetProperty("enum",out var choices)&&choices.ValueKind==JsonValueKind.Array
            &&!choices.EnumerateArray().Any(choice=>choice.ValueKind==value.ValueKind&&choice.GetRawText()==value.GetRawText()))
            return $"'{path}' has a value outside the allowed choices";

        if(value.ValueKind==JsonValueKind.Array&&schema.TryGetProperty("items",out var itemSchema))
        {
            var index=0;
            foreach(var item in value.EnumerateArray())
            {
                var error=ValidateValue(item,itemSchema,$"{path}[{index}]");
                if(error is not null)return error;
                index++;
            }
        }

        if(value.ValueKind==JsonValueKind.Object&&schema.TryGetProperty("additionalProperties",out var nestedAdditional)&&nestedAdditional.ValueKind==JsonValueKind.Object)
            foreach(var property in value.EnumerateObject())
            {
                var error=ValidateValue(property.Value,nestedAdditional,$"{path}.{property.Name}");
                if(error is not null)return error;
            }

        return null;
    }
}
