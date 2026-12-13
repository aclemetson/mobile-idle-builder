// Haptics bridge for Assets/Scripts/Accessibility/Haptics.cs (p3, Settings > Haptics).
// kind: 1 light, 2 medium, 3 heavy impact, 4 the "success" notification pattern (HapticKind).
// UIKit feedback generators must be used on the main thread; Unity calls in on it, but dispatch anyway.

#import <UIKit/UIKit.h>

extern "C" {

void MIB_Haptic(int kind)
{
    dispatch_async(dispatch_get_main_queue(), ^{
        if (kind == 4)
        {
            UINotificationFeedbackGenerator *g = [[UINotificationFeedbackGenerator alloc] init];
            [g prepare];
            [g notificationOccurred:UINotificationFeedbackTypeSuccess];
#if !__has_feature(objc_arc)
            [g release];
#endif
            return;
        }
        UIImpactFeedbackStyle style = kind == 3 ? UIImpactFeedbackStyleHeavy
                                    : kind == 2 ? UIImpactFeedbackStyleMedium
                                                : UIImpactFeedbackStyleLight;
        UIImpactFeedbackGenerator *g = [[UIImpactFeedbackGenerator alloc] initWithStyle:style];
        [g prepare];
        [g impactOccurred];
#if !__has_feature(objc_arc)
        [g release];
#endif
    });
}

}
