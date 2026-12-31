// A tap of the iPhone's own motor (PhoneVibration.cs). An iPad has none, and does nothing.
#import <UIKit/UIKit.h>

extern "C" void DeadSpaceHaptics_Tap(float strength)
{
    static UIImpactFeedbackGenerator* tap = nil;
    if (tap == nil) tap = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleHeavy];
    [tap impactOccurredWithIntensity:strength];
    [tap prepare];
}
