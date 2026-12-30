using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DisplayMagicianShared;
using McMaster.Extensions.CommandLineUtils;
using McMaster.Extensions.CommandLineUtils.Validation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static System.Net.Mime.MediaTypeNames;

namespace DisplayMagicianConsole
{
    internal class Program
    {

        public enum ERRORLEVEL : int
        {
            OK = 0, // Errorlevel returned when everything has worked as it should
            CANCELED_BY_USER = 1,  // Errorlevel returned when an action was cancelled by a user           
            PROFILE_UNKNOWN = 50, // Errorlevel used in CurrentProfile to return the fact the current display profile is not a saved profile, and so is unknown.
            ERROR_EXCEPTION = 100,  // Errorlevel returned when an excption of some kind has occurred.
            ERROR_CANNOT_FIND_SHORTCUT = 101,  // Errorlevel returned when RunShortcut command is used, and it cannot find the shortcut to run
            ERROR_CANNOT_FIND_PROFILE = 102,  // Errorlevel returned when RunProfile command is used, and it cannot find the profile to apply
            ERROR_APPLYING_PROFILE = 103,  // Errorlevel returned when RunProfile command is used, and it cannot apply the profile for some reason
            ERROR_UNKNOWN_COMMAND = 104, // Errorlevel returned when DisplayMagician is given an unregonised command
            ERROR_PROFILE_SETTINGS_ALREADY_EXIST = 105, // Errorlevel returned when CreateProfile command is used, and the current display settings already match an existing saved profile
            ERROR_PROFILE_NAME_TAKEN = 106, // Errorlevel returned when CreateProfile command is used, and the supplied name is already used by a different profile (and -force was not supplied)
            ERROR_CREATING_PROFILE = 107, // Errorlevel returned when CreateProfile command is used, and the profile could not be saved for an unexpected reason
        };

        public static CancellationTokenSource AppCancellationTokenSource = new CancellationTokenSource();
        //Instantiate a Singleton of the Semaphore with a value of 1. This means that only 1 thread can be granted access at a time.
        public static SemaphoreSlim AppBackgroundTaskSemaphoreSlim = new SemaphoreSlim(1, 1);
        public static string AppVersion = ThisAssembly.AssemblyFileVersion;
        public static bool verboseMode = false;
        public static bool parseableMode = false;

        static int Main(string[] args)
        {

            // Set up the command line processing
            var app = new CommandLineApplication
            {
                AllowArgumentSeparator = true,
                UnrecognizedArgumentHandling = UnrecognizedArgumentHandling.Throw,
            };

            app.Description = "DisplayMagician is an open source tool for automatically configuring your displays and sound for a game or application" + Environment.NewLine + "from a single Windows Shortcut. DisplayMagicianConsole is the command line component of DisplayMagician.";
            app.ExtendedHelpText = "DisplayMagicianConsole allows you to view your current Display Profile or change your Display Profile from a command line.";

            app.GetFullNameAndVersion();
            app.MakeSuggestionsInErrorMessage = true;
            app.HelpOption("-?|-h|--help", inherited: true);

            app.VersionOption("-V|--version", () => {
                return string.Format("{0} v{1}", Assembly.GetExecutingAssembly().GetName().Name, AppVersion);
            });

            CommandOption verbose= app.Option("-v", "Communicate more about what is happening whilst doing it", CommandOptionType.NoValue);
            CommandOption parseable = app.Option("-p", "Make the output easier to parse with regex", CommandOptionType.NoValue);

            // This is the ChangeProfile command
            app.Command(DisplayMagicianStartupAction.ChangeProfile.ToString(), (runProfileCmd) =>
            {
                
                var argumentProfile = runProfileCmd.Argument("\"Profile_UUID\"|\"Name\"", "(required) The UUID or name of a saved display profile.").IsRequired();

                //description and help text of the command.
                runProfileCmd.Description = "Use this command to change to a display profile of your choosing.";
                CommandOption verboseProfile = runProfileCmd.Option("-v", "Communicate more about what is happening whilst doing it", CommandOptionType.NoValue);
                CommandOption parseableProfile = runProfileCmd.Option("-p", "Make the output easier to parse with regex", CommandOptionType.NoValue);

                runProfileCmd.OnExecute(() =>
                {
                    if (verboseProfile.HasValue()) verboseMode = true;
                    if (parseableProfile.HasValue()) parseableMode = true;

                    if (verboseMode) Console.WriteLine($"Program/Main: ChangeProfile commandline command was invoked!");

                    try
                    {
                        ERRORLEVEL errLevel = RunProfile(argumentProfile.Value);
                        return (int)errLevel;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Program/Main: Exception running ApplyProfile {argumentProfile.Value}: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                        return (int)ERRORLEVEL.ERROR_EXCEPTION;
                    }
                });
            });

            // This is the CurrentProfile command
            // This will output the current display profile if one matches, or 'Unknown'
            app.Command(DisplayMagicianStartupAction.CurrentProfile.ToString(), (currentProfileCmd) =>
            {                
                //description and help text of the command.
                currentProfileCmd.Description = "Use this command to output the name of the display profile currently in use. It will return 'UNKNOWN' if the display profile doesn't match any saved display profiles";
                CommandOption verboseProfile = currentProfileCmd.Option("-v", "Communicate more about what is happening whilst doing it", CommandOptionType.NoValue);
                CommandOption parseableProfile =currentProfileCmd.Option("-p", "Make the output easier to parse with regex", CommandOptionType.NoValue);

                currentProfileCmd.OnExecute(() =>
                {
                    if (verboseProfile.HasValue()) verboseMode = true;
                    if (parseableProfile.HasValue()) parseableMode = true;

                    if (verboseMode) Console.WriteLine($"Program/Main: CurrentProfile commandline command was invoked!");
                    ERRORLEVEL errLevel = CurrentProfile();
                    return (int)errLevel;
                });
            });

            // This is the AllProfiles command
            // This will output the list of all saved display profiles that DisplayMagician knows about
            app.Command(DisplayMagicianStartupAction.AllProfiles.ToString(), (allProfilesCmd) =>
            {
                
                //description and help text of the command.
                allProfilesCmd.Description = "Use this command to output the details for all the display profiles saved in DisplayMagician. It will return 'NONE' if there are no display profiles saved";
                CommandOption verboseProfile = allProfilesCmd.Option("-v", "Communicate more about what is happening whilst doing it", CommandOptionType.NoValue);
                CommandOption parseableProfile = allProfilesCmd.Option("-p", "Make the output easier to parse with regex", CommandOptionType.NoValue);

                allProfilesCmd.OnExecute(() =>
                {
                    if (verboseProfile.HasValue()) verboseMode = true;
                    if (parseableProfile.HasValue()) parseableMode = true;
                    if (verboseMode) Console.WriteLine($"Program/Main: AllProfiles commandline command was invoked!");
                    ERRORLEVEL errLevel = AllProfiles();
                    return (int)errLevel;
                });
            });

            // This is the CreateProfile command
            // This will save the current display configuration as a new named profile
            app.Command(DisplayMagicianStartupAction.CreateProfile.ToString(), (createProfileCmd) =>
            {
                var argumentName = createProfileCmd.Argument("\"Name\"", "(required) The name to give the new display profile.").IsRequired();

                //description and help text of the command.
                createProfileCmd.Description = "Use this command to save the current display configuration as a new display profile.";
                CommandOption forceCreateProfile = createProfileCmd.Option("-force", "Force replacement of an existing profile that has the same name (only applies to name conflicts; duplicate display settings are always blocked)", CommandOptionType.NoValue);
                CommandOption verboseCreateProfile = createProfileCmd.Option("-v", "Communicate more about what is happening whilst doing it", CommandOptionType.NoValue);
                CommandOption parseableCreateProfile = createProfileCmd.Option("-p", "Make the output easier to parse with regex", CommandOptionType.NoValue);

                createProfileCmd.OnExecute(() =>
                {
                    if (verboseCreateProfile.HasValue()) verboseMode = true;
                    if (parseableCreateProfile.HasValue()) parseableMode = true;

                    if (verboseMode) Console.WriteLine($"Program/Main: CreateProfile commandline command was invoked!");

                    try
                    {
                        ERRORLEVEL errLevel = CreateProfile(argumentName.Value, forceCreateProfile.HasValue());
                        return (int)errLevel;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Program/Main: Exception running CreateProfile: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                        return (int)ERRORLEVEL.ERROR_EXCEPTION;
                    }
                });
            });

            // This is the default action without a command supplied
            app.OnExecute(() =>
            {
                if (verbose.HasValue()) verboseMode = true;
                if (parseable.HasValue()) parseableMode = true;

                if (verboseMode) Console.WriteLine($"Program/Main: Starting the app normally as there was no command supplied...");
                
                if (verboseMode) Console.WriteLine($"Program/Main: Showing the CurrentProfile command by default!");
                ERRORLEVEL errLevel = CurrentProfile();
                return (int)errLevel;
            });

            // Starting the actual commandline parsing app
            try
            {
                // This begins the actual execution of the application
                return app.Execute(args);
            }
            catch (CommandParsingException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return (int)ERRORLEVEL.ERROR_UNKNOWN_COMMAND;
            }
            catch (Exception ex)
            {
                //Console.WriteLine($"Program/Main commandParsingException: {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                // You'll always want to catch this exception, otherwise it will generate a messy and confusing error for the end user.
                // the message will usually be something like:
                // "Unrecognized command or argument '<invalid-command>'"
                Console.WriteLine($"Program/Main exception: ERROR - Unable to execute application: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return (int)ERRORLEVEL.ERROR_EXCEPTION;
            }

        }

        private static bool InitialiseProfiles()
        {
            if (ProfileRepository.InitialiseRepository(interactiveRecovery: false))
                return true;

            Console.Error.WriteLine($"Could not load the display profiles from {ProfileRepository.ProfileStorageFileName}. {ProfileRepository.ProfileLoadError}");
            return false;
        }

        public static ERRORLEVEL CurrentProfile()
        {
            if (!InitialiseProfiles())
                return ERRORLEVEL.ERROR_EXCEPTION;

            if (verboseMode) Console.WriteLine($"Program/CurrentProfile: Finding the current profile in use");

            // Lookup the profile
            ProfileItem currentProfile;
            string profileName = "UNKNOWN";
            string profileUUID = "UNKNOWN";
            ERRORLEVEL errLevel = ERRORLEVEL.OK;
            try
            {
                ProfileRepository.UpdateActiveProfile();
                currentProfile = ProfileRepository.GetActiveProfile();
                if (currentProfile is ProfileItem)
                {
                    profileName = currentProfile.Name;
                    profileUUID = currentProfile.UUID;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Program/CurrentProfile: ERROR - Exception while trying to get the name and UUID of the DisplayMagician profile currently in use: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                errLevel = ERRORLEVEL.ERROR_EXCEPTION;
            }

            if (!parseableMode) Console.WriteLine($"Display Profile currently in use:");

            if (parseableMode)
            {
                Console.WriteLine($"{profileName}|{profileUUID}");
            }            
            else
            {
                Console.WriteLine($"- \"{profileName}\" (UUID: \"{profileUUID}\")");
            }

            return errLevel;
        }


        public static ERRORLEVEL RunProfile(string profileUUID)
        {
            if (!InitialiseProfiles())
                return ERRORLEVEL.ERROR_EXCEPTION;

            //Console.WriteLine($"Program/RunProfile: Running profile {profileName}");
            ERRORLEVEL errLevel = ERRORLEVEL.OK;

            Regex validateUUIDRegex = new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-5][0-9a-f]{3}-[089ab][0-9a-f]{3}-[0-9a-f]{12}$");

            if (validateUUIDRegex.IsMatch(profileUUID))
            {
                if (ProfileRepository.AllProfiles.Where(p => p.UUID.Equals(profileUUID)).Any())
                {
                    if (verboseMode) Console.WriteLine($"Program/RunProfile: Found profile with UUID {profileUUID} and now starting to apply the profile");

                    // Get the profile
                    ProfileItem profileToUse = ProfileRepository.AllProfiles.Where(p => p.UUID.Equals(profileUUID)).First();

                    ApplyProfileResult result = Program.ApplyProfileTask(profileToUse);
                    if (result == ApplyProfileResult.Cancelled)
                        errLevel = ERRORLEVEL.CANCELED_BY_USER;
                    else if (!ProfileRepository.IsLayoutApplied(result))
                        errLevel = ERRORLEVEL.ERROR_APPLYING_PROFILE;
                }
                else
                {
                    Console.WriteLine($"Program/RunProfile: ERROR - We tried looking for a profile with UUID {profileUUID} and couldn't find it. It probably is an old display profile that has been deleted previously by the user.");
                    errLevel = ERRORLEVEL.ERROR_CANNOT_FIND_PROFILE;
                }
            }
            else
            {
                if (ProfileRepository.AllProfiles.Where(p => p.Name.Equals(profileUUID)).Any())
                {
                    if (verboseMode) Console.WriteLine($"Program/RunProfile: Found profile with Name {profileUUID} and now starting to apply the profile");

                    // Get the profile
                    ProfileItem profileToUse = ProfileRepository.AllProfiles.Where(p => p.Name.Equals(profileUUID)).First();

                    ApplyProfileResult result = Program.ApplyProfileTask(profileToUse);
                    if (result == ApplyProfileResult.Cancelled)
                        errLevel = ERRORLEVEL.CANCELED_BY_USER;
                    else if (!ProfileRepository.IsLayoutApplied(result))
                        errLevel = ERRORLEVEL.ERROR_APPLYING_PROFILE;
                }
                else
                {
                    Console.WriteLine($"Program/RunProfile: ERROR - We tried looking for a profile with a Name {profileUUID} and couldn't find it. It probably is an old display profile that has been deleted previously by the user.");
                    errLevel = ERRORLEVEL.ERROR_CANNOT_FIND_PROFILE;
                }
            }      

            return errLevel;
        }

        public static ERRORLEVEL AllProfiles()
        {
            if (!InitialiseProfiles())
                return ERRORLEVEL.ERROR_EXCEPTION;

            if (verboseMode) Console.WriteLine($"Program/AllProfiles: Getting all saved profile");

            ERRORLEVEL errLevel = ERRORLEVEL.OK;

            if (!parseableMode) Console.WriteLine($"Saved Display Profiles:");

            try
            {
                foreach (ProfileItem profile in ProfileRepository.AllProfiles)
                {
                    if (parseableMode)
                    {
                        Console.WriteLine($"{profile.Name}|{profile.UUID}");
                    }
                    else
                    {
                        Console.WriteLine($"- \"{profile.Name}\" (UUID: \"{profile.UUID}\")");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Program/CurrentProfile: ERROR - Exception while trying to get the list of all saved DisplayMagician profiles: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                errLevel = ERRORLEVEL.ERROR_EXCEPTION;
            }            

            return errLevel;
        }

        public static ERRORLEVEL CreateProfile(string name, bool force)
        {
            if (!InitialiseProfiles())
                return ERRORLEVEL.ERROR_EXCEPTION;

            if (verboseMode) Console.WriteLine($"Program/CreateProfile: Attempting to create a new display profile named \"{name}\"");

            ERRORLEVEL errLevel = ERRORLEVEL.OK;

            // Step 1 — capture the current display settings into a new ProfileItem
            ProfileItem newProfile = new ProfileItem();
            try
            {
                if (!newProfile.CreateProfileFromCurrentDisplaySettings())
                {
                    Console.WriteLine($"Program/CreateProfile: ERROR - Failed to read the current display settings.");
                    return ERRORLEVEL.ERROR_EXCEPTION;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Program/CreateProfile: ERROR - Exception while reading the current display settings: - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return ERRORLEVEL.ERROR_EXCEPTION;
            }

            newProfile.Name = name;
            if (verboseMode) Console.WriteLine($"Program/CreateProfile: Saving profile \"{name}\" to the profile repository.");
            CreateDisplayProfileResult result = ProfileRepository.CreateProfile(newProfile, force, out ProfileItem conflict);
            if (result == CreateDisplayProfileResult.DuplicateLayout)
            {
                if (parseableMode)
                    Console.WriteLine($"DUPLICATE_SETTINGS|{conflict.Name}|{conflict.UUID}");
                else
                    Console.WriteLine($"Program/CreateProfile: ERROR - The current display settings are already saved as profile \"{conflict.Name}\" (UUID: \"{conflict.UUID}\").");
                return ERRORLEVEL.ERROR_PROFILE_SETTINGS_ALREADY_EXIST;
            }
            if (result == CreateDisplayProfileResult.DuplicateName)
            {
                if (parseableMode)
                    Console.WriteLine($"NAME_TAKEN|{conflict.Name}|{conflict.UUID}");
                else
                    Console.WriteLine($"Program/CreateProfile: ERROR - A profile named \"{name}\" already exists (UUID: \"{conflict.UUID}\"). Use -force to replace a uniquely named profile.");
                return ERRORLEVEL.ERROR_PROFILE_NAME_TAKEN;
            }
            if (result != CreateDisplayProfileResult.Saved)
            {
                Console.Error.WriteLine($"Program/CreateProfile: ERROR - The profile \"{name}\" could not be saved to the profile repository.");
                return ERRORLEVEL.ERROR_CREATING_PROFILE;
            }

            if (parseableMode)
            {
                Console.WriteLine($"{newProfile.Name}|{newProfile.UUID}");
            }
            else
            {
                Console.WriteLine($"Display profile \"{newProfile.Name}\" (UUID: \"{newProfile.UUID}\") created successfully.");
            }

            return errLevel;
        }

        internal static int ReadDisplayProfileStepDelayMs(string settingsFileName)
        {
            string json;
            try
            {
                json = File.ReadAllText(settingsFileName, AtomicFile.JsonEncoding);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                // A fresh console installation may not have a settings file yet.
                return ProfileRepository.DefaultDisplayProfileStepDelayMs;
            }

            JObject settingsFile = JObject.Parse(json);
            if (settingsFile["Settings"] is not JObject settings)
                throw new InvalidDataException("Settings.json does not contain a Settings object.");
            JToken delay = settings["DisplayProfileStepDelayMs"];
            if (delay == null || delay.Type == JTokenType.Null)
                return ProfileRepository.DefaultDisplayProfileStepDelayMs;
            if (delay.Type != JTokenType.Integer || (long)delay < 0 || (long)delay > ProfileRepository.MaxDisplayProfileStepDelayMs)
                throw new InvalidDataException("DisplayProfileStepDelayMs must be an integer between 0 and 5000.");
            return (int)delay;
        }

        public static ApplyProfileResult ApplyProfileTask(ProfileItem profile)
        {
            //Asynchronously wait to enter the Semaphore. If no-one has been granted access to the Semaphore, code execution will proceed, otherwise this thread waits here until the semaphore is released 
            //await Program.AppBackgroundTaskSemaphoreSlim.WaitAsync(0);
            bool gotGreenLightToProceed = Program.AppBackgroundTaskSemaphoreSlim.Wait(0);
            if (gotGreenLightToProceed)
            {
                if (verboseMode) Console.WriteLine($"Program/ApplyProfileTask: Got exclusive control of the ApplyProfileTask");
            }
            else
            {
                Console.WriteLine($"Program/ApplyProfileTask: ERROR - Failed to get control of the ApplyProfileTask, so unable to continue. Returning an Error.");
                return ApplyProfileResult.Error;
            }
            ApplyProfileResult result;
            try
            {
                string settingsFileName = Path.Combine(ProfileRepository.AppDataPath, "Settings.json");
                int stepDelayMs;
                try
                {
                    stepDelayMs = ReadDisplayProfileStepDelayMs(settingsFileName);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is OverflowException || ex is DecoderFallbackException)
                {
                    Console.Error.WriteLine($"Program/ApplyProfileTask: Could not read the display profile step delay from {settingsFileName}: {ex.Message}");
                    return ApplyProfileResult.Error;
                }
                result = ProfileRepository.ApplyProfile(profile, CancellationToken.None, stepDelayMs);
            }
            finally
            {
                Program.AppBackgroundTaskSemaphoreSlim.Release();
            }

            if (result == ApplyProfileResult.Busy)
                Console.WriteLine("A display operation is already in progress in this Windows session. Try again when it finishes.");

            //taskToRun.RunSynchronously();
            //result = taskToRun.GetAwaiter().GetResult();                
            string warning = ProfileRepository.GetApplyWarning(result);
            if (warning != null)
            {
                Console.Error.WriteLine(warning);
                Console.WriteLine($"Successfully applied the '{profile.Name}' display layout.");
            }
            else if (result == ApplyProfileResult.Successful)
            {
                /*MainForm myMainForm = Program.AppMainForm;
                if (myMainForm.InvokeRequired)
                {
                    myMainForm.BeginInvoke((MethodInvoker)delegate {
                        myMainForm.UpdateNotifyIconText($"DisplayMagician ({profile.Name})");
                    });
                }
                else
                {
                    myMainForm.UpdateNotifyIconText($"DisplayMagician ({profile.Name})");
                }*/

                Console.WriteLine($"Successfully applied the '{profile.Name}' Display Profile.");
            }
            else if (result == ApplyProfileResult.AdapterUnavailable)
            {
                Console.WriteLine(ProfileRepository.DisplayAdapterUnavailableMessage);
            }
            else if (result == ApplyProfileResult.Cancelled)
            {
                Console.WriteLine($"Program/ApplyProfileTask: ERROR - The user cancelled changing to Profile {profile.Name}.");
            }
            else
            {
                Console.WriteLine($"Program/ApplyProfileTask: ERROR - Error applying the Profile {profile.Name}. Unable to change the display layout.");
            }

            // Replace the code above with this code when it is time for the UI rewrite, as it is non-blocking
            //result = await Task.Run(() => ProfileRepository.ApplyProfile(profile));
            return result;
        }
    }
}
