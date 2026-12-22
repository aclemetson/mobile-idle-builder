// Heat bridge for Assets/Scripts/Analytics/DevicePerf.cs (beta performance telemetry).
// Returns NSProcessInfoThermalState: 0 nominal, 1 fair, 2 serious, 3 critical.

#import <Foundation/Foundation.h>

extern "C" {

int MIB_ThermalState()
{
    return (int)[[NSProcessInfo processInfo] thermalState];
}

}
