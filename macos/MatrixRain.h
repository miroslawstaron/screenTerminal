#import <AppKit/AppKit.h>  // Import the Cocoa object, rectangle, and time types used here.
//
@interface MSTerminalMatrixRain : NSObject  // Declare the object's three public operations.
- (instancetype)initWithPreview:(BOOL)preview;  // Create a renderer sized for a preview or a full display.
- (void)reset;  // Randomize the streams at the start of a new animation phase.
- (void)drawInBounds:(NSRect)bounds elapsed:(NSTimeInterval)elapsed;  // Draw one frame using the time elapsed since the phase began.
@end  // End the public interface.
