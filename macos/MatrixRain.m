#import "MatrixRain.h"  // Import the renderer's public interface.
#import <CoreText/CoreText.h>  // Import the font and glyph drawing APIs.
//
enum { RainToneCount = 5, MaxTrailLength = 24 };  // Use five brightness levels and cap each stream at 24 characters.
static const UniChar rainCharacters[] = u"0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ#%*+-=<>[]{}";  // Choose digits, letters, and symbols from Menlo's monospaced glyphs.
enum { RainGlyphCount = sizeof(rainCharacters) / sizeof(*rainCharacters) - 1 };  // Count the characters without the ending null code unit.
//
// Mix the column and row into a stable random value without changing the animation on redraw.
static uint32_t mixBits(uint32_t value)  // Return a repeatable, scattered value for a given input.
{  // Begin the method body.
    value = (value ^ (value >> 16)) * 0x7feb352dU;  // Mix the high and low halves of the input with a bit shift and multiplication.
    value = (value ^ (value >> 15)) * 0x846ca68bU;  // Repeat the mixing with different constants to spread nearby inputs.
    return value ^ (value >> 16);  // Fold the high bits into the result one more time.
}  // End the method.
//
@implementation MSTerminalMatrixRain {  // Define the renderer and the state retained between frames.
    CTFontRef _font;  // Own the Core Text font used to draw the characters.
    CGFloat _columnWidth, _rowHeight, _ascent;  // Cache horizontal spacing, vertical spacing, and the baseline offset.
    CGGlyph _alphabet[RainGlyphCount];  // Map each character in the alphabet to its font glyph.
    NSMutableData *_glyphStorage, *_pointStorage;  // Reuse buffers for glyphs and their positions across frames.
    uint32_t _seed;  // Randomize the stream layout with a seed per animation phase.
}  // End the renderer's private instance fields.
//
- (instancetype)initWithPreview:(BOOL)preview  // Initialize a renderer for the size requested by the saver view.
{  // Begin the method body.
    self = [super init];  // Let NSObject initialize the instance.
    if (!self)  // Check that initialization succeeded.
        return nil;  // Return nil if the object could not be created.
//
    CGFloat size = preview ? 9 : 18;  // Use 9-point text in previews and 18-point text at full size.
    _font = CTFontCreateWithName(CFSTR("Menlo-Regular"), size, NULL);  // Create a Menlo font that renders all characters at an equal advance.
    CTFontGetGlyphsForCharacters(_font, rainCharacters, _alphabet, RainGlyphCount);  // Convert the fixed alphabet to Core Text's glyph identifiers once.
    _ascent = CTFontGetAscent(_font);  // Measure the height from the baseline to the top of the font.
    _columnWidth = ceil(size * 0.85);  // Leave a little horizontal space between streams.
    _rowHeight = ceil(_ascent + CTFontGetDescent(_font));  // Use the font's ascent and descent to space the rows.
    _glyphStorage = [NSMutableData data];  // Create an initially empty buffer for the glyph identifiers.
    _pointStorage = [NSMutableData data];  // Create a separate buffer for their drawing coordinates.
    [self reset];  // Choose the first random arrangement.
    return self;  // Return the fully initialized renderer.
}  // End the method.
//
- (void)dealloc  // Release resources when the renderer is destroyed.
{  // Begin the method body.
    CFRelease(_font);  // Balance the Core Foundation font creation with a release.
}  // End the method.
//
- (void)reset  // Start a fresh arrangement of raindrops.
{  // Begin the method body.
    _seed = arc4random();  // Choose a new seed without depending on the wall clock.
}  // End the method.
//
- (void)drawInBounds:(NSRect)bounds elapsed:(NSTimeInterval)elapsed  // Draw the digits and letters for the current frame.
{  // Begin the method body.
    if (NSIsEmptyRect(bounds))  // Look for zero-sized drawing regions during initialization or resizing.
        return;  // Skip a frame when it has no drawable area.
//
    NSInteger columns = (NSInteger)ceil(bounds.size.width / _columnWidth);  // Calculate how many streams fit, including a partial column at the edge.
    NSInteger rows = (NSInteger)ceil(bounds.size.height / _rowHeight);  // Calculate the number of visible rows, rounding up for partial rows.
    NSUInteger capacity = (NSUInteger)columns * MaxTrailLength;  // Reserve room for a maximum-length trail in each column.
    _glyphStorage.length = RainToneCount * capacity * sizeof(CGGlyph);  // Make one glyph buffer large enough for a batch per brightness level.
    _pointStorage.length = RainToneCount * capacity * sizeof(CGPoint);  // Allocate matching storage for every glyph's two-dimensional position.
    CGGlyph *glyphs = _glyphStorage.mutableBytes;  // Get a writable pointer to the glyph buffer.
    CGPoint *points = _pointStorage.mutableBytes;  // Get a writable pointer to the position buffer.
    NSUInteger counts[RainToneCount] = {0};  // Start each brightness batch with zero active glyphs.
//
    for (NSInteger column = 0; column < columns; column++) {  // Visit each vertical stream in the grid.
        uint32_t random = mixBits(_seed + (uint32_t)column);  // Give the column a repeatable random value for this phase.
        NSInteger trail = 9 + (random % (MaxTrailLength - 8));  // Vary the length of the trail between 9 and 24 characters.
        NSInteger period = rows + trail + 5 + (random >> 8) % 18;  // Give the stream time to fall offscreen and pause before it restarts.
        double speed = 5.0 + ((random >> 16) % 100) / 10.0;  // Choose how many rows the head moves through each second.
        NSUInteger step = (NSUInteger)(elapsed * speed) + ((random >> 5) % period);  // Convert elapsed time to row steps with a starting offset per column.
        NSInteger head = (NSInteger)(step % period);  // Wrap the position when the stream completes a full period.
        NSInteger first = MAX(0, head - rows + 1);  // Skip characters below the bottom row.
        NSInteger limit = MIN(trail, head + 1);  // Skip characters above the view or beyond the end of the trail.
        uint32_t stream = mixBits(random + (uint32_t)(step / period));  // Pick a different character pattern each time the stream restarts.
//
        CGFloat x = NSMinX(bounds) + column * _columnWidth;  // Calculate the column's x position from its grid index.
        for (NSInteger distance = first; distance < limit; distance++) {  // Visit only the characters that can be drawn on this frame.
            NSInteger row = head - distance;  // Count backward from the head to locate each glyph's row.
            NSUInteger tone = distance == 0 ? 0 : 1 + (distance - 1) * (RainToneCount - 1) / trail;  // Use the brightest color for the head and dim the rest with distance.
            NSUInteger index = tone * capacity + counts[tone]++;  // Append the glyph to the batch corresponding to its brightness.
            uint32_t value = mixBits(stream + (uint32_t)row);  // Mix the row number into the stream identity to pick a stable character.
            glyphs[index] = _alphabet[value % RainGlyphCount];  // Look up the font's glyph identifier using the randomized index.
            points[index] = CGPointMake(x, NSMaxY(bounds) - _ascent - row * _rowHeight);  // Calculate its baseline from the top of the Core Graphics bounds.
        }  // End the block.
    }  // End the block.
//
    static const CGFloat colors[RainToneCount][3] = {  // Define the RGB colors in order from brightest to dimmest.
        {0.72, 1.0, 0.78}, {0.16, 0.89, 0.38}, {0.08, 0.64, 0.27},  // Set the head color and the two bright tail colors.
        {0.04, 0.40, 0.17}, {0.01, 0.22, 0.09},  // Fade the far end of each stream to dark green.
    };  // End the brightness palette.
    CGContextRef context = NSGraphicsContext.currentContext.CGContext;  // Get the graphics context AppKit prepared for this draw call.
    CGContextSaveGState(context);  // Save its state before adjusting the coordinates for Core Text.
    CGContextTranslateCTM(context, 0, NSMinY(bounds) + NSMaxY(bounds));  // Move the origin so the flip reflects around the view's bounds.
    CGContextScaleCTM(context, 1, -1);  // Flip the vertical axis because Core Text draws with y pointing up.
    CGContextSetTextMatrix(context, CGAffineTransformIdentity);  // Ensure that the text itself has no extra transform.
    for (NSUInteger tone = 0; tone < RainToneCount; tone++) {  // Draw all glyphs of a given brightness together.
        NSUInteger offset = tone * capacity;  // Locate the start of this batch in the shared buffers.
        CGContextSetRGBFillColor(context, colors[tone][0], colors[tone][1], colors[tone][2], 1);  // Select the green shade for this batch.
        CTFontDrawGlyphs(_font, glyphs + offset, points + offset, counts[tone], context);  // Draw the batch with its glyphs and the corresponding coordinates.
    }  // End the block.
    CGContextRestoreGState(context);  // Restore the context so later AppKit drawing uses its original settings.
}  // End the method.
@end  // End the Matrix rain renderer implementation.
