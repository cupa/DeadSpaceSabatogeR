// The iPhone and iPad's own file chooser, and saving a picture to Photos. The C# side polls (IosFilePicker.cs,
// PhoneGallery.cs), as it does Android's PhoneFiles.java.
#import <UIKit/UIKit.h>
#import <Photos/Photos.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

extern UIViewController* UnityGetGLViewController(void);

enum { StateIdle = 0, StateChoosing = 1, StateCopying = 2, StatePicked = 3, StateCancelled = 4, StateFailed = 5 };

static volatile int s_state = StateIdle;
static NSString* s_text = @"";

static void Finish(int state, NSString* text)
{
    @synchronized ([NSFileManager class]) { s_text = [text copy] ?: @""; }
    s_state = state;
}

@interface DeadSpaceFileChooser : NSObject <UIDocumentPickerDelegate, UIAdaptivePresentationControllerDelegate>
@property (nonatomic, copy) NSString* folder;
@end

@implementation DeadSpaceFileChooser

- (void)documentPicker:(UIDocumentPickerViewController*)controller didPickDocumentsAtURLs:(NSArray<NSURL*>*)urls
{
    NSURL* chosen = urls.firstObject;
    if (chosen == nil) { Finish(StateCancelled, @""); return; }
    s_state = StateCopying;
    NSString* folder = self.folder;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        // asCopy: the system has already put a copy in the app's temporary folder; it only needs moving.
        NSFileManager* files = [NSFileManager defaultManager];
        NSError* error = nil;
        NSString* target = [folder stringByAppendingPathComponent:chosen.lastPathComponent];
        BOOL scoped = [chosen startAccessingSecurityScopedResource];
        BOOL ok = [files createDirectoryAtPath:folder withIntermediateDirectories:YES attributes:nil error:&error];
        if (ok)
        {
            // The new file goes in beside the old one and only then takes its place.
            NSString* part = [target stringByAppendingString:@".part"];
            [files removeItemAtPath:part error:nil];
            ok = [files moveItemAtPath:chosen.path toPath:part error:&error];
            if (!ok) ok = [files copyItemAtPath:chosen.path toPath:part error:&error];
            if (ok)
            {
                [files removeItemAtPath:target error:nil];
                ok = [files moveItemAtPath:part toPath:target error:&error];
            }
            if (!ok) [files removeItemAtPath:part error:nil];
        }
        if (scoped) [chosen stopAccessingSecurityScopedResource];
        if (!ok) { Finish(StateFailed, error.localizedDescription); return; }
        // The player still has the original: don't fill their iCloud backup with it.
        [[NSURL fileURLWithPath:target] setResourceValue:@YES forKey:NSURLIsExcludedFromBackupKey error:nil];
        Finish(StatePicked, target);
    });
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController*)controller { Finish(StateCancelled, @""); }

// Swiped away.
- (void)presentationControllerDidDismiss:(UIPresentationController*)controller
{
    if (s_state == StateChoosing) Finish(StateCancelled, @"");
}

@end

static DeadSpaceFileChooser* s_chooser;

extern "C"
{
    void DeadSpaceFiles_Choose(const char* folder)
    {
        NSString* path = [NSString stringWithUTF8String:folder];
        s_state = StateChoosing;
        dispatch_async(dispatch_get_main_queue(), ^{
            s_chooser = [DeadSpaceFileChooser new];
            s_chooser.folder = path;
            // Any file: iOS knows no type for an .apk, and the game checks what is inside.
            UIDocumentPickerViewController* picker =
                [[UIDocumentPickerViewController alloc] initForOpeningContentTypes:@[UTTypeData, UTTypeArchive] asCopy:YES];
            picker.delegate = s_chooser;
            picker.allowsMultipleSelection = NO;
            [UnityGetGLViewController() presentViewController:picker animated:YES completion:nil];
            picker.presentationController.delegate = s_chooser;
        });
    }

    int DeadSpaceFiles_State(void) { return s_state; }

    // Freed by the C# marshaller.
    char* DeadSpaceFiles_Text(void)
    {
        @synchronized ([NSFileManager class]) { return strdup(s_text.UTF8String ?: ""); }
    }

    // Asks to add to Photos the first time. False if the player has said no.
    bool DeadSpaceFiles_SavePicture(const void* bytes, int length)
    {
        PHAuthorizationStatus status = [PHPhotoLibrary authorizationStatusForAccessLevel:PHAccessLevelAddOnly];
        if (status == PHAuthorizationStatusDenied || status == PHAuthorizationStatusRestricted) return false;
        NSData* png = [NSData dataWithBytes:bytes length:length];
        [PHPhotoLibrary requestAuthorizationForAccessLevel:PHAccessLevelAddOnly handler:^(PHAuthorizationStatus answer) {
            if (answer != PHAuthorizationStatusAuthorized && answer != PHAuthorizationStatusLimited) return;
            [[PHPhotoLibrary sharedPhotoLibrary] performChanges:^{
                [[PHAssetCreationRequest creationRequestForAsset] addResourceWithType:PHAssetResourceTypePhoto data:png options:nil];
            } completionHandler:^(BOOL saved, NSError* error) {
                if (!saved) NSLog(@"[Wallpaper] Not saved: %@", error);
            }];
        }];
        return true;
    }
}
