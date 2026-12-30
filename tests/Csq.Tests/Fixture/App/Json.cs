using System.Text.Json.Serialization;

namespace Shop.App;

public class Receipt
{
    public int Number { get; set; }
}

[JsonSerializable(typeof(Receipt))]
public partial class ReceiptContext : JsonSerializerContext;
