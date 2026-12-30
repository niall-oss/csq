namespace Shop.Core;

public partial class Order
{
    private void Validate()
    {
        if (Total < 0)
            Submit();
    }

    public int this[int line] => line;
}

public record Line(int Quantity)
{
    public override string ToString() => "line";
}
