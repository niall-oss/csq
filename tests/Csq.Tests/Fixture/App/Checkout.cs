using Multi;
using Shop.Core;

namespace Shop.App;

public class Checkout
{
    private readonly Func<int, int> _discount = new HalfOff().Apply;

    public int ThroughInterface(IDiscount discount) => discount.Apply(100);

    public int Direct(HalfOff half, TenOff ten) => half.Apply(1) + ten.Apply(2);

    public int WithCode(HalfOff half) => half.Apply(1, "x");

    public string Name() => nameof(HalfOff.Apply);

    public void Pay(Order order)
    {
        order.Total = 5;
        order.Total += order.Total;
        order.Note ??= "";
        order.Submit();
        var line = new Line(Quantity: 2);
        Console.WriteLine(order[0] + line.Quantity + Clock.Ticks());
    }

    public Order Create() => new(3);

    public string Describe(Shape shape, Circle circle, Square square) =>
        shape.Describe() + circle.Describe() + square.Describe();
}
