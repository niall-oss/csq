namespace Shop.Core;

public interface IDiscount
{
    int Apply(int price);
}

public class HalfOff : IDiscount
{
    public int Apply(int price) => price / 2;

    public int Apply(int price, string code) => code == "" ? price : Apply(price);
}

public class TenOff : IDiscount
{
    public int Apply(int price) => price - 10;
}

public abstract class Shape
{
    public virtual string Describe() => "shape";
}

public class Circle : Shape
{
    public override string Describe() => "circle, " + base.Describe();
}

public class Square : Shape
{
    public override string Describe() => "square";
}
