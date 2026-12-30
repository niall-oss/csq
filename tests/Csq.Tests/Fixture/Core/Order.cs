namespace Shop.Core;

/// <summary>Raised by <see cref="Submit"/>.</summary>
public partial class Order
{
    public int Total { get; set; }

    public string? Note;

    public Order(int total) => Total = total;

    public void Submit() => Validate();
}
