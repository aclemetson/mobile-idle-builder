// Sign in with Apple bridge for AppleSignInBridge (Assets/Scripts/Services/AppleSignInBridge.cs), issue #564.
// AuthenticationServices.framework and the Sign in with Apple entitlement are added by
// Assets/Scripts/Editor/IOSAppleSignInPostProcess.cs. Like TrackingAuthorization.mm, the result is read back by
// polling (MIB_AppleSignInState / MIB_AppleSignInValue), which keeps the bridge free of callbacks into managed code.

#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <AuthenticationServices/AuthenticationServices.h>
#include "UnityInterface.h"

// 0 idle, 1 waiting for the player, 2 signed in, 3 failed, 4 cancelled by the player.
static int s_state = 0;
static NSString* s_idToken;
static NSString* s_authCode;
static NSString* s_email;
static NSString* s_error;
static NSString* s_user;

// 0 unknown, 1 waiting, 2 authorized, 3 revoked, 4 not found, 5 transferred (AppleAccess in AppleNonce.cs).
// Written from Apple's background queue, read from Unity's main thread.
static volatile int s_access = 0;

static NSString* MIB_Utf8(NSData* data)
{
    return data != nil ? [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] : nil;
}

@interface MIBAppleSignInDelegate : NSObject <ASAuthorizationControllerDelegate, ASAuthorizationControllerPresentationContextProviding>
@end

@implementation MIBAppleSignInDelegate

- (void)authorizationController:(ASAuthorizationController*)controller didCompleteWithAuthorization:(ASAuthorization*)authorization
{
    if ([authorization.credential isKindOfClass:[ASAuthorizationAppleIDCredential class]])
    {
        ASAuthorizationAppleIDCredential* cred = (ASAuthorizationAppleIDCredential*)authorization.credential;
        s_idToken  = MIB_Utf8(cred.identityToken);
        s_authCode = MIB_Utf8(cred.authorizationCode);
        s_user     = cred.user;    // stable for this person across our team's apps
        s_email    = cred.email;   // only on the first sign-in for this app; often a private relay address
        s_state    = s_idToken.length > 0 ? 2 : 3;
        if (s_state == 3) s_error = @"Apple returned no identity token.";
    }
    else
    {
        s_error = @"Unexpected credential type.";
        s_state = 3;
    }
}

- (void)authorizationController:(ASAuthorizationController*)controller didCompleteWithError:(NSError*)error
{
    s_error = error.localizedDescription;
    s_state = error.code == ASAuthorizationErrorCanceled ? 4 : 3;
}

- (ASPresentationAnchor)presentationAnchorForAuthorizationController:(ASAuthorizationController*)controller
{
    return UnityGetGLView().window;
}

@end

static MIBAppleSignInDelegate* s_delegate;

extern "C" {

// Shows Apple's sign-in sheet (asking for the email). Ignored while a sign-in is already waiting.
// hashedNonce comes back in the identity token, where the caller checks it.
void MIB_AppleSignInStart(const char* hashedNonce)
{
    if (s_state == 1) return;
    s_state = 1;
    s_idToken = s_authCode = s_email = s_error = s_user = nil;
    NSString* nonce = hashedNonce != NULL ? [NSString stringWithUTF8String:hashedNonce] : nil;   // copied: the caller frees it
    dispatch_async(dispatch_get_main_queue(), ^{
        ASAuthorizationAppleIDRequest* request = [[[ASAuthorizationAppleIDProvider alloc] init] createRequest];
        request.requestedScopes = @[ ASAuthorizationScopeEmail ];
        request.nonce = nonce;
        ASAuthorizationController* controller = [[ASAuthorizationController alloc] initWithAuthorizationRequests:@[ request ]];
        if (s_delegate == nil) s_delegate = [[MIBAppleSignInDelegate alloc] init];
        controller.delegate = s_delegate;
        controller.presentationContextProvider = s_delegate;
        [controller performRequests];
    });
}

int MIB_AppleSignInState()
{
    return s_state;
}

// 0 identity token, 1 authorization code, 2 email, 3 error, 4 Apple's user id. A malloc'd copy (the marshaller frees it), or NULL.
const char* MIB_AppleSignInValue(int field)
{
    NSString* value = field == 0 ? s_idToken : field == 1 ? s_authCode : field == 2 ? s_email : field == 4 ? s_user : s_error;
    if (value == nil) return NULL;
    return strdup([value UTF8String]);
}

// Asks whether the person still lets the app use their Apple account. Poll MIB_AppleAccessState for the answer.
void MIB_AppleAccessStart(const char* userId)
{
    if (userId == NULL) { s_access = 0; return; }
    s_access = 1;
    NSString* user = [NSString stringWithUTF8String:userId];
    [[[ASAuthorizationAppleIDProvider alloc] init] getCredentialStateForUserID:user
        completion:^(ASAuthorizationAppleIDProviderCredentialState state, NSError* error)
    {
        // An error comes with "not found"; it says nothing about the account.
        if (error != nil) { s_access = 0; return; }
        switch (state)
        {
            case ASAuthorizationAppleIDProviderCredentialAuthorized:  s_access = 2; break;
            case ASAuthorizationAppleIDProviderCredentialRevoked:     s_access = 3; break;
            case ASAuthorizationAppleIDProviderCredentialNotFound:    s_access = 4; break;
            case ASAuthorizationAppleIDProviderCredentialTransferred: s_access = 5; break;
            default:                                                  s_access = 0; break;
        }
    }];
}

int MIB_AppleAccessState()
{
    return s_access;
}

}
