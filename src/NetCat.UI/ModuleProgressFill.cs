using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NetCat.UI;

// A clipped part of the card's background; it never participates in layout or
// intercepts input. Animation interpolates only between real reported values.
public sealed class ModuleProgressFill:FrameworkElement
{
    public static readonly DependencyProperty PercentProperty=DependencyProperty.Register(nameof(Percent),typeof(double),typeof(ModuleProgressFill),new FrameworkPropertyMetadata(0d,Changed));
    public static readonly DependencyProperty FillProperty=DependencyProperty.Register(nameof(Fill),typeof(Brush),typeof(ModuleProgressFill),new FrameworkPropertyMetadata(Brushes.Transparent,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IndeterminateProperty=DependencyProperty.Register(nameof(Indeterminate),typeof(bool),typeof(ModuleProgressFill),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly DependencyProperty DisplayedProperty=DependencyProperty.Register("Displayed",typeof(double),typeof(ModuleProgressFill),new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
    public double Percent{get=>(double)GetValue(PercentProperty);set=>SetValue(PercentProperty,value);}
    public Brush Fill{get=>(Brush)GetValue(FillProperty);set=>SetValue(FillProperty,value);}
    public bool Indeterminate{get=>(bool)GetValue(IndeterminateProperty);set=>SetValue(IndeterminateProperty,value);}
    private static void Changed(DependencyObject obj,DependencyPropertyChangedEventArgs args)
    {
        var view=(ModuleProgressFill)obj;double next=double.IsFinite(view.Percent)?Math.Clamp(view.Percent,0,100):0;
        var old=(double)view.GetValue(DisplayedProperty);view.BeginAnimation(DisplayedProperty,null);view.SetValue(DisplayedProperty,next);
        if(view.IsVisible&&SystemParameters.ClientAreaAnimation&&next>=old)
            view.BeginAnimation(DisplayedProperty,new DoubleAnimation(old,next,TimeSpan.FromMilliseconds(140)){FillBehavior=FillBehavior.Stop});
    }
    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);var box=new Rect(RenderSize);if(box.IsEmpty)return;
        context.PushClip(new RectangleGeometry(box,10,10));
        if(Indeterminate){context.PushOpacity(.35);context.DrawRectangle(Fill,null,box);context.Pop();}
        else context.DrawRectangle(Fill,null,new Rect(0,0,box.Width*(double)GetValue(DisplayedProperty)/100,box.Height));
        context.Pop();
    }
}
