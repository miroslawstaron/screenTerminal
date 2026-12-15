#import <ScreenSaver/ScreenSaver.h>  // Import the macOS screen saver view and preferences APIs.
#import <QuartzCore/QuartzCore.h>  // Import the monotonic clock used to time the animation.
#import "MatrixRain.h"  // Import the optional falling-character renderer.
//
static NSString *const prompt = @"$ ";  // Show a familiar shell prompt before the first source character.
static NSString *const settingsKey = @"Settings";  // Store the options together under one preference key.
static NSString *const messageKey = @"Message";  // Identify the user's first end message.
static NSString *const matrixRainKey = @"MatrixRain";  // Identify the user's choice of animation.
static NSString *const defaultMessage = @"I'm software and I build myself";  // Use this message for a new installation.
//
enum {  // Give each numeric setting a fixed position in the settings table.
    MessageFontSize,  // Index the font size for the end message.
    TypingDuration,  // Index the time spent typing or showing rain.
    MessageDuration,  // Index the time the end message stays on screen.
    SettingCount,  // Use the last enum value as the number of fields.
};  // End the list of setting indexes.
//
static const struct {  // Define one structure for the metadata shared by the form and preferences.
    NSString *key;  // Store the name used in the preference dictionary.
    NSString *label;  // Store the label displayed in the options sheet.
    NSInteger minimum, maximum, initial;  // Keep the accepted range and default value in the same record.
} numberSettings[] = {  // Create the table indexed by the enum above.
    [MessageFontSize] = {@"FontSize", @"Message font size", 8, 72, 32},  // Accept 8 to 72 points and start at 32.
    [TypingDuration] = {@"TypingDurationSeconds", @"Typing time (s, 0 = automatic)", 0, 300, 0},  // Allow up to 300 seconds, with zero selecting automatic pacing.
    [MessageDuration] = {@"MessageDurationSeconds", @"Message time (s)", 1, 300, 10},  // Accept 1 to 300 seconds and default to 10 seconds.
};  // End the table of numeric options.
//
static NSString *const logoNames[] = {  // List the bundled PNG resources without their extensions.
    @"ai-engineering-lab", @"agentic-ai", @"paperzone", @"metriczone",  // Include one entry for each logo in the rotation.
};  // End the logo list.
enum { LogoCount = sizeof(logoNames) / sizeof(*logoNames) };  // Compute the number of logos from the array at compile time.
//
@interface TerminalSaverView : ScreenSaverView  // Declare the class the system loads from the bundle.
@end  // The inherited ScreenSaverView methods are the public interface.
//
@implementation TerminalSaverView {  // Define the private fields owned by each screen saver view.
    NSBundle *_bundle;  // Keep the resource bundle separate from the host application's bundle.
    ScreenSaverDefaults *_defaults;  // Read and write preferences under this screen saver's identifier.
    NSString *_source;  // Keep the prompt and bundled source in one string.
    NSFont *_terminalFont;  // Reuse a monospaced font for the terminal.
    NSArray<NSColor *> *_palette;  // Rotate through these colors after each message.
    NSArray<NSString *> *_messages;  // Keep the custom and built-in messages in display order.
    NSInteger _numbers[SettingCount];  // Hold the validated values used by the animation.
    NSWindow *_settingsSheet;  // Keep the configuration window alive while it is displayed.
    NSTextField *_messageField;  // Hold the control that edits the end message.
    NSTextField *_numberFields[SettingCount];  // Map each numeric input to its setting index.
    NSTextField *_validationLabel;  // Display input errors next to the form.
    NSButton *_matrixRainCheckbox;  // Hold the checkbox used to choose the animation.
    MSTerminalMatrixRain *_matrixRain;  // A non-nil renderer means that digital rain is enabled.
//
    NSArray<NSValue *> *_lines;  // Cache rows as ranges into the source string.
    NSUInteger _columns, _typedLength, _colorIndex, _messageIndex;  // Track wrap width, revealed characters, current color, and current message.
    CFTimeInterval _phaseStart, _lastTick;  // Store the start of the phase and the previous frame time in seconds.
    double _typedCharacters;  // Keep fractional characters between animation frames.
    BOOL _running, _showingMessage;  // Track the view's lifecycle and whether the end message is visible.
    uint32_t _logoOrder[LogoCount], _nextLogo, _logoIndex;  // Track the shuffled round, its next position, and the previous logo.
    NSImage *_logo;  // Hold the image being displayed with the end message.
}  // End the private instance fields.
//
- (instancetype)initWithFrame:(NSRect)frame isPreview:(BOOL)preview  // Initialize one saver view for a full screen or a preview.
{  // Begin the method body.
    self = [super initWithFrame:frame isPreview:preview];  // Let ScreenSaverView establish its frame and preview state.
    if (!self)  // Check whether the superclass could create the view.
        return nil;  // Report a failed initialization to the host.
//
    _bundle = [NSBundle bundleForClass:[TerminalSaverView class]];  // Locate the bundle that owns this class.
    NSURL *url = [_bundle URLForResource:@"TerminalSaverView" withExtension:@"m"];  // Find the source file embedded by the build script.
    if (!url)  // Check that the source resource was found.
        return nil;  // A terminal view requires a valid source file.
    NSString *source = [NSString stringWithContentsOfURL:url encoding:NSUTF8StringEncoding error:NULL];  // Read the text with its expected UTF-8 encoding.
    if (source.length == 0)  // Check for a read failure or an empty source file.
        return nil;  // Stop loading when there is no text to display.
    _source = [prompt stringByAppendingString:source];  // Place the shell prompt ahead of the source.
    _terminalFont = [NSFont monospacedSystemFontOfSize:preview ? 8 : 18 weight:NSFontWeightRegular];  // Use smaller type in the space available to the system preview.
    _palette = @[  // Build the list of sRGB colors in cycle order.
        [NSColor colorWithSRGBRed:0 green:1 blue:128.0 / 255 alpha:1],  // Start the first cycle in green.
        [NSColor colorWithSRGBRed:193.0 / 255 green:154.0 / 255 blue:107.0 / 255 alpha:1],  // Use a warm brown in the second cycle.
        [NSColor colorWithSRGBRed:220.0 / 255 green:220.0 / 255 blue:220.0 / 255 alpha:1],  // Use light gray in the third cycle.
        [NSColor colorWithSRGBRed:1 green:64.0 / 255 blue:64.0 / 255 alpha:1],  // Use red in the fourth cycle.
    ];  // End the color array.
    _typedLength = prompt.length;  // Make the prompt visible before the animation starts.
    _nextLogo = _logoIndex = LogoCount;  // Use a past-the-end index to request a shuffle on first use.
    _defaults = [ScreenSaverDefaults defaultsForModuleWithName:_bundle.bundleIdentifier];  // Scope preferences to the bundle identifier selected by macOS.
    self.animationTimeInterval = preview ? 0.050 : 0.032;  // Request a slower animation timer for previews.
    return self;  // Return the initialized view.
}  // End the method.
//
- (BOOL)isFlipped { return YES; }  // Put the origin at the top so increasing y moves down.
- (BOOL)isOpaque { return YES; }  // Tell AppKit that the view fills its own background.
//
- (void)loadSettings  // Load the persisted options into the current view.
{  // Begin the method body.
    NSDictionary *settings = [_defaults dictionaryForKey:settingsKey];  // Read the dictionary, which can be nil on first use.
    if (![settings[matrixRainKey] isEqual:@YES]) {  // Treat an absent or false value as terminal mode.
        _matrixRain = nil;  // Release any renderer from the previous rain mode.
    } else if (!_matrixRain) {  // Create a renderer only when switching to rain.
        _matrixRain = [[MSTerminalMatrixRain alloc] initWithPreview:self.isPreview];  // Choose a rain font size appropriate for this view.
    }  // End the block.
    NSString *message = settings[messageKey];  // Read the custom message from the settings.
    if (![message isKindOfClass:[NSString class]])  // Verify that the saved object is a string.
        message = defaultMessage;  // Use the built-in message when the preference is missing or invalid.
    NSOrderedSet<NSString *> *messages = [NSOrderedSet orderedSetWithArray:@[  // Preserve display order while dropping duplicate messages.
        message, defaultMessage, @"I scroll, therefore I am.", @"You went idle. I got to work.",  // Put the custom message before the built-in rotation.
        @"I write what I am.", @"My source is showing.", @"The cursor blinks. I begin again.",  // Add three messages about the terminal and its source.
        @"You just watched me tell my own story.", @"I know how this ends. I wrote it.",  // Add two messages about the screen saver's own output.
        @"I take myself one line at a time.", @"Still here. Still compiling my thoughts.",  // Add two messages about typing and compiling.
        @"End of file. See you at line one.",  // End the rotation with a message about starting over.
    ]];  // Close the array and create the ordered set.
    _messages = messages.array;  // Use an array so the current message can be selected by index.
    for (NSUInteger i = 0; i < SettingCount; i++) {  // Check each saved numeric option against its metadata.
        NSNumber *number = settings[numberSettings[i].key];  // Look up the object using the setting's preference key.
        double value = [number isKindOfClass:[NSNumber class]] ? number.doubleValue : NAN;  // Reject missing values and values saved with the wrong type.
        _numbers[i] = value >= numberSettings[i].minimum && value <= numberSettings[i].maximum &&  // Accept only values between the recorded minimum and maximum.
                      value == floor(value) ? (NSInteger)value : numberSettings[i].initial;  // Require a whole number or fall back to the default value.
    }  // End the block.
}  // End the method.
//
- (void)beginTypingAtTime:(CFTimeInterval)now  // Start a new typing or rain phase using the supplied clock time.
{  // Begin the method body.
    _showingMessage = NO;  // Switch from the end-message screen to the animation.
    _typedCharacters = 0;  // Clear any fractional typing progress from the last cycle.
    _typedLength = prompt.length;  // Show only the shell prompt to start the terminal phase.
    _phaseStart = _lastTick = now;  // Reset both the elapsed-time and frame-time baselines.
    [_matrixRain reset];  // Randomize the rain streams if rain is enabled.
    self.needsDisplay = YES;  // Ask AppKit to show the first frame of the new phase.
}  // End the method.
//
- (void)startAnimation  // Start or resume the screen saver through its lifecycle hook.
{  // Begin the method body.
    [self loadSettings];  // Read the current saved options before starting.
    _messageIndex = _colorIndex = 0;  // Start with the first message and color.
    [self beginTypingAtTime:CACurrentMediaTime()];  // Use the monotonic clock to initialize the phase.
    _running = YES;  // Allow animation callbacks to change the view.
    [super startAnimation];  // Let ScreenSaverView start its animation timer.
}  // End the method.
//
- (void)stopAnimation  // Stop the screen saver through its lifecycle hook.
{  // Begin the method body.
    _running = NO;  // Ignore any late callbacks after the view stops.
    [super stopAnimation];  // Let the superclass stop its timer.
}  // End the method.
//
- (void)chooseLogo  // Select the next logo for the end message.
{  // Begin the method body.
    if (_nextLogo == LogoCount) {  // Refill the order when all four logos have been displayed.
        for (uint32_t i = 0; i < LogoCount; i++)  // Visit every position in the logo array.
            _logoOrder[i] = i;  // Fill the order with each logo's original index.
        for (uint32_t i = LogoCount - 1; i > 0; i--) {  // Work backward through the array for a Fisher-Yates shuffle.
            uint32_t j = arc4random_uniform(i + 1);  // Pick a random position from the unshuffled prefix.
            uint32_t logo = _logoOrder[i];  // Keep the current index while swapping the two positions.
            _logoOrder[i] = _logoOrder[j];  // Move the selected logo into its final shuffled position.
            _logoOrder[j] = logo;  // Return the displaced index to the unshuffled prefix.
        }  // End the block.
        // Avoid repeating a logo at the boundary between two rounds.
        if (_logoOrder[0] == _logoIndex) {  // Check whether the new round begins with the logo just displayed.
            uint32_t j = 1 + arc4random_uniform(LogoCount - 1);  // Pick another position anywhere after the first.
            _logoOrder[0] = _logoOrder[j];  // Put that different logo at the start of the round.
            _logoOrder[j] = _logoIndex;  // Move the previous logo somewhere else in the round.
        }  // End the block.
        _nextLogo = 0;  // Start reading the new shuffled order at its beginning.
    }  // End the block.
    _logoIndex = _logoOrder[_nextLogo++];  // Take the next logo and advance the index for the following cycle.
    _logo = [_bundle imageForResource:logoNames[_logoIndex]];  // Load the selected image from the screen saver bundle.
}  // End the method.
//
- (void)animateOneFrame  // Advance the current phase when the system's timer fires.
{  // Begin the method body.
    if (!_running)  // Check the lifecycle flag before changing any animation state.
        return;  // Do nothing after the screen saver has stopped.
//
    CFTimeInterval now = CACurrentMediaTime();  // Read a clock that is independent of changes to the system date.
    CFTimeInterval elapsed = now - _phaseStart;  // Calculate how many seconds the current phase has lasted.
    if (_showingMessage) {  // Handle the end-message phase separately from the animation.
        if (elapsed >= _numbers[MessageDuration]) {  // Move to the next cycle once the configured hold time expires.
            _colorIndex = (_colorIndex + 1) % _palette.count;  // Advance the text color and wrap at the end of the palette.
            _messageIndex = (_messageIndex + 1) % _messages.count;  // Advance the message and wrap at the end of the rotation.
            [self beginTypingAtTime:now];  // Begin typing or drawing rain again.
        }  // End the block.
        return;  // Keep the same message visible until its time has elapsed.
    }  // End the block.
//
    NSUInteger length = _source.length - prompt.length;  // Calculate the number of characters that follow the shell prompt.
    NSInteger duration = _numbers[TypingDuration];  // Read the configured animation duration in seconds.
    if (duration > 0) {  // A positive duration defines when typing or rain must finish.
        _typedCharacters = length * (elapsed / duration);  // Translate elapsed time into the corresponding source position.
    } else {  // Use automatic pacing when the duration is zero.
        uint32_t speed = self.isPreview ? 60 + arc4random_uniform(61) : 120 + arc4random_uniform(81);  // Pick a random typing speed, with a smaller range for previews.
        _typedCharacters += (now - _lastTick) * speed;  // Multiply the rate by the time since the previous frame.
    }  // End the block.
    _lastTick = now;  // Save the current frame time for the next update.
    NSUInteger nextLength = prompt.length + (NSUInteger)MIN(_typedCharacters, length);  // Clamp progress to the available text before converting to an index.
    if (nextLength == _typedLength && !_matrixRain)  // Skip redraws with no new text unless the rain is moving.
        return;  // Leave the previous frame on screen when it is still current.
//
    _typedLength = nextLength;  // Record the character count to be drawn on this frame.
    if (_typedLength == _source.length) {  // End the animation once all source characters have been accounted for.
        [self chooseLogo];  // Select an image for the message screen.
        _showingMessage = YES;  // Switch the renderer to the end message.
        _phaseStart = now;  // Start timing the message independently of the animation phase.
    }  // End the block.
    self.needsDisplay = YES;  // Schedule painting for new text, moving rain, or the end screen.
}  // End the method.
//
- (void)wrapSourceAtColumns:(NSUInteger)columns  // Compute fixed-width rows for the current number of columns.
{  // Begin the method body.
    if (_columns == columns)  // Check whether the cached layout fits the current width.
        return;  // Reuse the cached ranges when the width has not changed.
//
    NSMutableArray<NSValue *> *lines = [NSMutableArray array];  // Collect the new source ranges without copying the text itself.
    NSUInteger start = 0;  // Begin at the first UTF-16 position in the source.
    while (start <= _source.length) {  // Continue through the end so a final newline can create an empty row.
        NSRange rest = NSMakeRange(start, _source.length - start);  // Describe the part of the source that still needs to be laid out.
        NSRange newline = [_source rangeOfString:@"\n" options:0 range:rest];  // Find the next hard newline in that remaining range.
        NSUInteger end = newline.location == NSNotFound ? _source.length : newline.location;  // Use the end of the string when there is no further newline.
        while (end - start > columns) {  // Break long logical lines into rows that fit the terminal.
            [lines addObject:[NSValue valueWithRange:NSMakeRange(start, columns)]];  // Store one full row as a source start and length.
            start += columns;  // Move forward to the next part of the logical line.
        }  // End the block.
        [lines addObject:[NSValue valueWithRange:NSMakeRange(start, end - start)]];  // Store the remaining characters, including an empty logical row.
        start = end + 1;  // Skip the newline before processing the next logical line.
    }  // End the block.
    _lines = lines;  // Cache the newly computed rows for painting and scrolling.
    _columns = columns;  // Remember the column count used to produce them.
}  // End the method.
//
- (NSUInteger)lastTypedLine  // Find the final row reached by the typing animation.
{  // Begin the method body.
    NSUInteger first = 0, limit = _lines.count;  // Set the search bounds with an exclusive upper limit.
    while (first + 1 < limit) {  // Narrow the search while there is another candidate row.
        NSUInteger middle = first + (limit - first) / 2;  // Pick the midpoint between the two remaining bounds.
        NSUInteger start = _lines[middle].rangeValue.location;  // Read the source position where that row begins.
        // A newline advances to the next row; a soft wrap waits for its first character.
        NSUInteger visibleAt = start + ([_source characterAtIndex:start - 1] != '\n');  // Show hard newlines at once and soft wraps when their first character appears.
        if (_typedLength >= visibleAt)  // Check whether the typing animation has reached this row.
            first = middle;  // Keep this row as a candidate and look farther down.
        else  // Otherwise the answer must be in the earlier part of the search.
            limit = middle;  // Exclude the midpoint and all rows after it.
    }  // End the block.
    return first;  // Return the last visible row's index.
}  // End the method.
//
- (void)drawTerminalInRect:(NSRect)bounds  // Draw the source text inside the screen saver's bounds.
{  // Begin the method body.
    CGFloat margin = self.isPreview ? 5 : 10;  // Leave extra space around text on a full-size display.
    NSRect viewport = NSInsetRect(bounds, margin, margin);  // Inset each edge to make the rectangle available to the text.
    if (NSIsEmptyRect(viewport))  // Check whether the view is too small to hold text.
        return;  // Skip drawing until there is room for the viewport.
//
    NSDictionary *attributes = @{NSFontAttributeName: _terminalFont,  // Start the attributes with the fixed-width font.
                                 NSForegroundColorAttributeName: _palette[_colorIndex]};  // Use the current palette color for the characters.
    CGFloat cellWidth = [@"W" sizeWithAttributes:attributes].width;  // Measure one character to determine how many columns fit.
    CGFloat lineHeight = ceil(_terminalFont.ascender - _terminalFont.descender + _terminalFont.leading);  // Round up the font's metrics to get a consistent line height.
    [self wrapSourceAtColumns:MAX(1, (NSUInteger)floor(viewport.size.width / cellWidth))];  // Rewrap for the new viewport width and allow at least one column.
    NSUInteger last = [self lastTypedLine];  // Find the newest row visible at the current character count.
    NSUInteger visible = MAX(1, (NSUInteger)floor(viewport.size.height / lineHeight));  // Determine how many whole rows fit, with room for at least one clipped row.
    NSUInteger first = last + 1 - MIN(visible, last + 1);  // Scroll the viewport so the newest row is visible at the bottom.
    [NSGraphicsContext saveGraphicsState];  // Save the graphics state before changing the clip.
    NSRectClip(viewport);  // Prevent text from drawing into the margins.
    for (NSUInteger i = first; i <= last; i++) {  // Draw only the rows that fit in the viewport.
        NSRange range = _lines[i].rangeValue;  // Retrieve this row's range from the cached layout.
        range.length = MIN(range.length, _typedLength - range.location);  // Limit the final row to text the animation has already revealed.
        NSString *text = [_source substringWithRange:range];  // Extract this row's visible text from the source string.
        [text drawAtPoint:NSMakePoint(NSMinX(viewport), NSMinY(viewport) + (i - first) * lineHeight)  // Place the row using its offset from the first visible row.
            withAttributes:attributes];  // Apply the same font and color attributes to each row.
    }  // End the block.
    [NSGraphicsContext restoreGraphicsState];  // Restore the clip so it does not affect other drawing.
}  // End the method.
//
- (void)drawMessageInRect:(NSRect)bounds  // Draw the paired logo and end message.
{  // Begin the method body.
    CGFloat margin = MIN(20, MIN(bounds.size.width, bounds.size.height) / 10);  // Scale down the margins for very small preview areas.
    NSRect content = NSInsetRect(bounds, margin, margin);  // Define the rectangle available to the logo and message.
    if (NSIsEmptyRect(content))  // Check whether there is room to draw anything.
        return;  // Skip the frame if the inset rectangle is empty.
//
    CGFloat width = content.size.width, height = content.size.height;  // Use the dimensions of the available content area.
    NSSize imageSize = _logo.size;  // Read the logo's original dimensions before fitting it.
    CGFloat gap = 0;  // Keep the gap at zero until there is an image to separate from the text.
    if (imageSize.width > 0 && imageSize.height > 0) {  // Check that the logo has valid dimensions.
        CGFloat scale = MIN(width * 0.75 / imageSize.width, height * 0.45 / imageSize.height);  // Fit both dimensions while preserving the original aspect ratio.
        imageSize = NSMakeSize(imageSize.width * scale, imageSize.height * scale);  // Apply the same scale to the image's width and height.
        gap = MIN(28, height / 16);  // Place a gap below the image that scales down for previews.
    }  // End the block.
//
    CGFloat points = _numbers[MessageFontSize];  // Start with the user's selected font size.
    if (self.isPreview)  // Fit the text conservatively when used in the preview.
        points = MIN(points, MAX(1, height / 10));  // Limit the size to a fraction of the available height.
    NSMutableParagraphStyle *paragraph = [[NSMutableParagraphStyle alloc] init];  // Create the paragraph layout used to measure and draw the text.
    paragraph.alignment = NSTextAlignmentCenter;  // Center each line of the message.
    NSDictionary *attributes = @{  // Collect the drawing attributes in a dictionary.
        NSFontAttributeName: [NSFont monospacedSystemFontOfSize:points weight:NSFontWeightBold],  // Use a bold monospaced font for the end message.
        NSForegroundColorAttributeName: _palette[_colorIndex],  // Reuse the current terminal color for the message.
        NSParagraphStyleAttributeName: paragraph,  // Apply the centered paragraph style when wrapping lines.
    };  // End the text attributes dictionary.
    NSString *message = _messages[_messageIndex];  // Select the current message by its rotation index.
    NSStringDrawingOptions options = NSStringDrawingUsesLineFragmentOrigin | NSStringDrawingUsesFontLeading;  // Include line wrapping and font line spacing during measurement.
    CGFloat available = height - imageSize.height - gap;  // Reserve the space already used by the logo and gap.
    NSRect measured = [message boundingRectWithSize:NSMakeSize(width, available)  // Measure the wrapped text in the remaining rectangle.
                                           options:options attributes:attributes];  // Measure with the same options and attributes used for drawing.
    CGFloat textHeight = MIN(ceil(measured.size.height), available);  // Round up to whole points without exceeding the available height.
    CGFloat y = NSMinY(content) + (height - imageSize.height - gap - textHeight) / 2;  // Center the combined logo, gap, and message vertically.
    [_logo drawInRect:NSMakeRect(NSMidX(content) - imageSize.width / 2, y, imageSize.width, imageSize.height)  // Position the logo at the horizontal center of the content.
             fromRect:NSZeroRect operation:NSCompositingOperationSourceOver fraction:1 respectFlipped:YES hints:nil];  // Draw the full image with alpha and respect the view's flipped coordinates.
    NSRect textRect = NSMakeRect(NSMinX(content), y + imageSize.height + gap, width, textHeight);  // Place the text below the image with the measured gap.
    [message drawWithRect:textRect options:options attributes:attributes];  // Draw the wrapped message with the chosen font, color, and alignment.
}  // End the method.
//
- (void)drawRect:(NSRect)dirtyRect  // Redraw the portion of the screen saver AppKit has marked dirty.
{  // Begin the method body.
    [[NSColor blackColor] setFill];  // Choose black for the background fill.
    NSRectFill(dirtyRect);  // Clear the region AppKit asked this view to repaint.
    if (_showingMessage)  // Give the end-message phase priority over either animation.
        [self drawMessageInRect:self.bounds];  // Draw the logo and text across the full bounds.
    else if (_matrixRain)  // Otherwise check whether the optional rain renderer is active.
        [_matrixRain drawInBounds:self.bounds elapsed:_lastTick - _phaseStart];  // Pass the view bounds and the elapsed animation time to the renderer.
    else  // Fall back to the terminal when rain is disabled.
        [self drawTerminalInRect:self.bounds];  // Draw the portion of the source text revealed so far.
}  // End the method.
//
- (BOOL)hasConfigureSheet { return YES; }  // Tell the system to offer an Options button for this saver.
//
- (NSWindow *)configureSheet  // Return the native configuration sheet to System Settings.
{  // Begin the method body.
    if (_settingsSheet.sheetParent)  // Check whether this sheet already belongs to a parent window.
        return _settingsSheet;  // Keep the existing form and its edits while the sheet is open.
//
    NSDictionary *settings = [_defaults dictionaryForKey:settingsKey];  // Load the saved preferences to show in the form.
    NSString *message = settings[messageKey];  // Read the end message currently stored on disk.
    _messageField = [NSTextField textFieldWithString:  // Create the text field with the existing preference.
        [message isKindOfClass:[NSString class]] ? message : defaultMessage];  // Fall back to the default message if the preference is not a string.
    _messageField.usesSingleLineMode = YES;  // Make the control edit one line instead of wrapping.
    [_messageField.widthAnchor constraintEqualToConstant:220].active = YES;  // Give the message field a comfortable fixed width in points.
    NSMutableArray<NSArray<NSView *> *> *rows = [NSMutableArray arrayWithObject:  // Start the form grid with the message row.
        @[[NSTextField labelWithString:@"End message"], _messageField]];  // Pair the message label with its editable control.
    for (NSUInteger i = 0; i < SettingCount; i++) {  // Add a row for each of the numeric settings.
        NSNumber *number = settings[numberSettings[i].key];  // Read the numeric preference for this row.
        _numberFields[i] = [NSTextField textFieldWithString:[number isKindOfClass:[NSNumber class]]  // Set up an editable text field for the value.
            ? number.stringValue : [@(numberSettings[i].initial) stringValue]];  // Show the saved number or its default as text.
        [_numberFields[i].widthAnchor constraintEqualToConstant:72].active = YES;  // Keep the numeric fields the same width.
        [rows addObject:@[[NSTextField labelWithString:numberSettings[i].label], _numberFields[i]]];  // Pair the setting label with its numeric field.
    }  // End the block.
    _matrixRainCheckbox = [NSButton checkboxWithTitle:@"Matrix-style rain" target:nil action:NULL];  // Create a checkbox whose value will be read when OK is pressed.
    _matrixRainCheckbox.state = [settings[matrixRainKey] isEqual:@YES] ? NSControlStateValueOn : NSControlStateValueOff;  // Set the checkbox from the saved preference or leave it unchecked.
    [rows addObject:@[[NSTextField labelWithString:@"Animation"], _matrixRainCheckbox]];  // Add the animation checkbox below the numeric options.
    NSGridView *grid = [NSGridView gridViewWithViews:rows];  // Turn the rows into a native two-column settings grid.
    grid.rowSpacing = 10;  // Put a small gap between form rows.
    grid.columnSpacing = 12;  // Separate the labels from their controls.
    [grid columnAtIndex:0].xPlacement = NSGridCellPlacementTrailing;  // Align the labels against the right edge of their column.
    [grid columnAtIndex:1].xPlacement = NSGridCellPlacementLeading;  // Align the input controls against the left edge of their column.
//
    _validationLabel = [NSTextField labelWithString:@""];  // Create an initially empty place for validation feedback.
    _validationLabel.textColor = [NSColor systemRedColor];  // Use the system red that fits the current appearance.
    [_validationLabel.heightAnchor constraintEqualToConstant:19].active = YES;  // Reserve vertical space so errors do not resize the sheet.
    NSButton *cancel = [NSButton buttonWithTitle:@"Cancel" target:self action:@selector(cancelSettings:)];  // Connect the Cancel button to the method that dismisses the sheet.
    cancel.keyEquivalent = @"\e";  // Pressing Escape triggers Cancel.
    NSButton *save = [NSButton buttonWithTitle:@"OK" target:self action:@selector(saveSettings:)];  // Connect OK to the method that validates and saves preferences.
    save.keyEquivalent = @"\r";  // Pressing Return triggers OK.
    NSStackView *buttons = [NSStackView stackViewWithViews:@[cancel, save]];  // Put the two buttons beside each other.
    NSStackView *form = [NSStackView stackViewWithViews:@[grid, _validationLabel, buttons]];  // Stack the grid, feedback, and buttons into the form.
    form.orientation = NSUserInterfaceLayoutOrientationVertical;  // Place the main form elements one above the other.
    form.alignment = NSLayoutAttributeTrailing;  // Align them along the trailing edge.
    form.spacing = 12;  // Separate the grid, feedback, and buttons by 12 points.
    form.edgeInsets = NSEdgeInsetsMake(20, 20, 20, 20);  // Leave padding around the inside edges of the sheet.
    [form layoutSubtreeIfNeeded];  // Resolve the layout before measuring the form.
    form.frame = (NSRect){NSZeroPoint, form.fittingSize};  // Set the form's size from the space its controls require.
//
    _settingsSheet = [[NSWindow alloc] initWithContentRect:form.frame styleMask:NSWindowStyleMaskTitled  // Create a titled native window using the form's dimensions.
                                                  backing:NSBackingStoreBuffered defer:YES];  // Use a double-buffered window and create it immediately.
    _settingsSheet.releasedWhenClosed = NO;  // Keep the window under the view's ownership until replaced.
    _settingsSheet.title = @"M's terminal settings";  // Set the title displayed by the system.
    _settingsSheet.contentView = form;  // Add the full form as the window's content view.
    _settingsSheet.initialFirstResponder = _messageField;  // Put keyboard focus in the message field first.
    return _settingsSheet;  // Let System Settings present the completed window as a sheet.
}  // End the method.
//
- (void)cancelSettings:(id)sender  // Handle the Cancel button or Escape key.
{  // Begin the method body.
    (void)sender;  // The button that sent the action is not needed here.
    [_settingsSheet.sheetParent endSheet:_settingsSheet returnCode:NSModalResponseCancel];  // End the sheet with the cancel code without saving the form.
}  // End the method.
//
- (void)saveSettings:(id)sender  // Handle the OK button or Return key.
{  // Begin the method body.
    (void)sender;  // The same save logic applies regardless of which control sent the action.
    [_settingsSheet makeFirstResponder:nil];  // Commit the editing field's current text before reading it.
    NSMutableDictionary *settings = [NSMutableDictionary dictionaryWithObject:_messageField.stringValue  // Begin building the complete group of preferences to save together.
                                                                        forKey:messageKey];  // Put the custom message under its existing settings key.
    for (NSUInteger i = 0; i < SettingCount; i++) {  // Validate every numeric field before writing preferences.
        NSScanner *scanner = [NSScanner scannerWithString:_numberFields[i].stringValue];  // Read the entered text with a scanner for whole numbers.
        NSInteger value;  // Hold the parsed number if scanning succeeds.
        NSInteger minimum = numberSettings[i].minimum, maximum = numberSettings[i].maximum;  // Look up this field's accepted range in the shared settings table.
        if (![scanner scanInteger:&value] || !scanner.isAtEnd || value < minimum || value > maximum) {  // Reject missing numbers, trailing text, and out-of-range values.
            _validationLabel.stringValue = [NSString stringWithFormat:  // Build an error message for the setting that failed.
                @"%@ must be between %ld and %ld.", numberSettings[i].label, (long)minimum, (long)maximum];  // Include the setting label and the valid minimum and maximum.
            [_settingsSheet makeFirstResponder:_numberFields[i]];  // Return focus to the field that needs correction.
            return;  // Keep the sheet open and leave the stored settings alone.
        }  // End the block.
        settings[numberSettings[i].key] = @(value);  // Wrap the validated integer as an object for the dictionary.
    }  // End the block.
    settings[matrixRainKey] = @(_matrixRainCheckbox.state == NSControlStateValueOn);  // Store whether the animation checkbox was enabled.
    [_defaults setObject:settings forKey:settingsKey];  // Save all options to the screen saver's preference domain.
    if (![_defaults synchronize]) {  // Ask ScreenSaverDefaults to write the preferences and report failure.
        _validationLabel.stringValue = @"The settings could not be saved.";  // Show an error if the preferences could not be saved.
        return;  // Keep the sheet open so the user can try again.
    }  // End the block.
    BOOL wasMatrixRain = _matrixRain != nil;  // Remember which renderer was running before reloading the settings.
    [self loadSettings];  // Apply the just-saved preference values to this view.
    _messageIndex = 0;  // Start the message rotation at the custom message again.
    if (wasMatrixRain != (_matrixRain != nil))  // Check whether the user switched animation modes.
        [self beginTypingAtTime:CACurrentMediaTime()];  // Start the chosen animation from its first frame.
    self.needsDisplay = YES;  // Request a redraw so the view reflects the saved preferences.
    [_settingsSheet.sheetParent endSheet:_settingsSheet returnCode:NSModalResponseOK];  // Close the successfully saved sheet using the standard OK code.
}  // End the method.
@end  // End the TerminalSaverView implementation.
