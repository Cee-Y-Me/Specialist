using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Popups;
using System.Net.Http;
using Microsoft.UI.Xaml.Media.Animation;

using Microsoft.UI.Text;
using Windows.Networking.NetworkOperators;

namespace EMR_Sinatech
{
    public sealed partial class AddPatientPage : Page
    {
        private ObservableCollection<DocumentItem> uploadedDocuments;
        private string patientId;
        private StorageFolder patientDatabaseFolder;
        private FirebasePatientService _firebaseService;
        private object PROJECT_ID = "emr-sytem";
        private StorageFile selectedProfilePhoto;
        private string profilePhotoUrl;

        // ✅ NEW: Individual document items for specific document types
        private DocumentItem referralDocument;
        private DocumentItem guaranteeDocument;
        private DocumentItem histologyDocument;
        private DocumentItem radiologyDocument;
        private DocumentItem bloodsDocument;
        private ObservableCollection<DocumentItem> otherDocuments = new ObservableCollection<DocumentItem>();

        public AddPatientPage()
        {
            this.InitializeComponent();
            this.Loaded += AddPatientPage_Loaded;
        }

        private async void AddPatientPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine("=== AddPatientPage Loading Started ===");
                await InitializeFormAsync();
                System.Diagnostics.Debug.WriteLine("=== AddPatientPage Loading Completed ===");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ CRITICAL ERROR Loading AddPatientPage: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"Stack Trace: {ex.StackTrace}");

                try
                {
                    var errorDialog = new ContentDialog
                    {
                        Title = "Page Load Error",
                        Content = $"Failed to load the Add Patient page:\n\n{ex.Message}\n\nPlease check your connection and try again.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await errorDialog.ShowAsync();

                    if (Frame.CanGoBack)
                    {
                        Frame.GoBack();
                    }
                }
                catch (Exception dialogEx)
                {
                    System.Diagnostics.Debug.WriteLine($"Error showing dialog: {dialogEx.Message}");
                    if (Frame.CanGoBack)
                    {
                        Frame.GoBack();
                    }
                }
            }
        }

        private async Task InitializeFormAsync()
        {
            System.Diagnostics.Debug.WriteLine("🔄 Starting InitializeFormAsync...");

            try
            {
                System.Diagnostics.Debug.WriteLine("Step 1: Initializing collections...");
                uploadedDocuments = new ObservableCollection<DocumentItem>();
                otherDocuments = new ObservableCollection<DocumentItem>();

                //if (DocumentsListView != null)
                //{
                //    DocumentsListView.ItemsSource = uploadedDocuments;
                //    System.Diagnostics.Debug.WriteLine("✅ Documents ListView initialized");
                //}

                System.Diagnostics.Debug.WriteLine("Step 2: Generating patient ID...");
                patientId = GeneratePatientId();
                if (PatientIdTextBox != null)
                {
                    PatientIdTextBox.Text = patientId;
                    System.Diagnostics.Debug.WriteLine($"✅ Patient ID generated: {patientId}");
                }

                System.Diagnostics.Debug.WriteLine("Step 3: Setting default dates...");
                if (DateOfBirthPicker != null)
                {
                    DateOfBirthPicker.Date = DateTime.Now.AddYears(-30);
                }
                if (OnsetDatePicker != null)
                {
                    OnsetDatePicker.Date = DateTime.Now;
                }
                System.Diagnostics.Debug.WriteLine("✅ Default dates set");

                System.Diagnostics.Debug.WriteLine("Step 4: Setting progress...");
                if (FormProgressBar != null)
                {
                    FormProgressBar.Value = 1;
                }

                System.Diagnostics.Debug.WriteLine("Step 5: Initializing Firebase service...");
                _firebaseService = new FirebasePatientService();
                System.Diagnostics.Debug.WriteLine("✅ Firebase service initialized");

                System.Diagnostics.Debug.WriteLine("Step 6: Applying modern styling...");
                ApplyModernStyling();
                System.Diagnostics.Debug.WriteLine("✅ Modern styling applied");

                System.Diagnostics.Debug.WriteLine("✅ InitializeFormAsync completed successfully");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ Error in InitializeFormAsync: {ex.Message}");
                throw;
            }
        }

        private void ApplyModernStyling()
        {
            this.Transitions = new TransitionCollection
            {
                new NavigationThemeTransition()
            };

            FormPivot.Transitions = new TransitionCollection
            {
                new PaneThemeTransition()
            };
        }

        private async Task InitializePatientDatabaseAsync()
        {
            try
            {
                StorageFolder localFolder = ApplicationData.Current.LocalFolder;
                patientDatabaseFolder = await localFolder.CreateFolderAsync("PatientDatabase", CreationCollisionOption.OpenIfExists);
            }
            catch (Exception ex)
            {
                await ShowError($"Error initializing patient database: {ex.Message}");
            }
        }

        private async Task<StorageFolder> GetPatientDatabaseFolderAsync()
        {
            if (patientDatabaseFolder == null)
            {
                try
                {
                    StorageFolder localFolder = ApplicationData.Current.LocalFolder;
                    patientDatabaseFolder = await localFolder.CreateFolderAsync(
                        "PatientDatabase",
                        CreationCollisionOption.OpenIfExists);
                    System.Diagnostics.Debug.WriteLine("✅ Patient database folder initialized on-demand");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"❌ Error getting patient database folder: {ex.Message}");
                    throw new Exception($"Failed to access local storage: {ex.Message}", ex);
                }
            }

            return patientDatabaseFolder;
        }

        private string GeneratePatientId()
        {
            Random random = new Random();
            string dateComponent = DateTime.Now.ToString("yyyyMMdd");
            string randomComponent = random.Next(1000, 9999).ToString();
            return $"PT-{dateComponent}-{randomComponent}";
        }

        #region Form Navigation Methods

        private void FormPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            FormProgressBar.Value = FormPivot.SelectedIndex + 1;
        }

        private void NextToMedicalHistory_Click(object sender, RoutedEventArgs e)
        {
            if (ValidatePersonalInfo())
            {
                FormPivot.SelectedIndex = 1;
            }
        }

        private void BackToPersonalInfo_Click(object sender, RoutedEventArgs e)
        {
            FormPivot.SelectedIndex = 0;
        }

        private void NextToComplaints_Click(object sender, RoutedEventArgs e)
        {
            if (ValidateMedicalHistory())
            {
                FormPivot.SelectedIndex = 2;
            }
        }

        private void BackToMedicalHistory_Click(object sender, RoutedEventArgs e)
        {
            FormPivot.SelectedIndex = 1;
        }

        private void NextToDocuments_Click(object sender, RoutedEventArgs e)
        {
            if (ValidateComplaints())
            {
                FormPivot.SelectedIndex = 3;
            }
        }

        private void BackToComplaints_Click(object sender, RoutedEventArgs e)
        {
            FormPivot.SelectedIndex = 2;
        }

        #endregion

        #region Form Validation Methods

        private bool ValidatePersonalInfo()
        {
            var errors = new List<string>();

            if (string.IsNullOrWhiteSpace(FirstNameTextBox.Text))
                errors.Add("First name is required");

            if (string.IsNullOrWhiteSpace(LastNameTextBox.Text))
                errors.Add("Last name is required");

            if (DateOfBirthPicker.Date == null)
                errors.Add("Date of birth is required");

            if (string.IsNullOrWhiteSpace(PhoneTextBox.Text))
                errors.Add("Phone number is required");

            if (errors.Any())
            {
                ShowValidationErrors(errors);
                return false;
            }

            return true;
        }

        private async void ShowValidationErrors(List<string> errors)
        {
            var dialog = new ContentDialog
            {
                Title = "Validation Required",
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "Please correct the following issues:",
                            FontWeight = FontWeights.SemiBold,
                            Margin = new Thickness(0, 0, 0, 12)
                        },
                        new ItemsControl
                        {
                            ItemsSource = errors.Select(e => $"• {e}").ToList()
                        }
                    }
                },
                CloseButtonText = "OK",
                DefaultButton = ContentDialogButton.Close
            };

            dialog.XamlRoot = this.XamlRoot;
            await dialog.ShowAsync();
        }

        private bool ValidateMedicalHistory()
        {
            return true;
        }

        private bool ValidateComplaints()
        {
            if (string.IsNullOrWhiteSpace(PrimaryComplaintTextBox.Text))
            {
                ShowErrorSync("Primary complaint is required.");
                return false;
            }

            return true;
        }

        private async Task ShowError(string message)
        {
            var dialog = new ContentDialog
            {
                Title = "Error",
                Content = message,
                CloseButtonText = "OK",
                XamlRoot = this.XamlRoot
            };
            await dialog.ShowAsync();
        }

        private void ShowErrorSync(string message)
        {
            _ = ShowError(message);
        }

        #endregion

        #region Photo and Document Upload Methods

        private async void UploadPhoto_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                FileOpenPicker openPicker = new FileOpenPicker();
                openPicker.ViewMode = PickerViewMode.Thumbnail;
                openPicker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
                openPicker.FileTypeFilter.Add(".jpg");
                openPicker.FileTypeFilter.Add(".jpeg");
                openPicker.FileTypeFilter.Add(".png");

                var app = App.Current as App;
                var mainWindow = app?.MainWindow;

                if (mainWindow != null)
                {
                    IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                    WinRT.Interop.InitializeWithWindow.Initialize(openPicker, hwnd);
                }
                else
                {
                    await ShowError("Unable to access main window for file picker.");
                    return;
                }

                StorageFile file = await openPicker.PickSingleFileAsync();
                if (file != null)
                {
                    var properties = await file.GetBasicPropertiesAsync();
                    if (properties.Size > 5 * 1024 * 1024)
                    {
                        await ShowError($"Profile photo is too large ({properties.Size / 1024.0 / 1024.0:F2} MB). Maximum size is 5MB.");
                        return;
                    }

                    selectedProfilePhoto = file;

                    using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
                    {
                        BitmapImage bitmapImage = new BitmapImage();
                        await bitmapImage.SetSourceAsync(stream);
                        ProfileImage.Source = bitmapImage;
                    }

                    System.Diagnostics.Debug.WriteLine($"Profile photo selected: {file.Name}");
                }
            }
            catch (Exception ex)
            {
                await ShowError($"Error selecting profile photo: {ex.Message}");
            }
        }

        // ✅ NEW: Specific document upload handlers
        private async void UploadReferral_Click(object sender, RoutedEventArgs e)
        {
            referralDocument = await PickAndDisplayDocumentAsync("Referral Letter", ReferralFileName, ReferralFileDisplay);
            if (referralDocument != null)
            {
                uploadedDocuments.Add(referralDocument);
            }
        }

        private async void UploadGuarantee_Click(object sender, RoutedEventArgs e)
        {
            guaranteeDocument = await PickAndDisplayDocumentAsync("Letter of Guarantee", GuaranteeFileName, GuaranteeFileDisplay);
            if (guaranteeDocument != null)
            {
                uploadedDocuments.Add(guaranteeDocument);
            }
        }

        private async void UploadHistology_Click(object sender, RoutedEventArgs e)
        {
            histologyDocument = await PickAndDisplayDocumentAsync("Histology Report", HistologyFileName, HistologyFileDisplay);
            if (histologyDocument != null)
            {
                uploadedDocuments.Add(histologyDocument);
            }
        }

        private async void UploadRadiology_Click(object sender, RoutedEventArgs e)
        {
            radiologyDocument = await PickAndDisplayDocumentAsync("Radiology Report", RadiologyFileName, RadiologyFileDisplay);
            if (radiologyDocument != null)
            {
                uploadedDocuments.Add(radiologyDocument);
            }
        }

        private async void UploadBloods_Click(object sender, RoutedEventArgs e)
        {
            bloodsDocument = await PickAndDisplayDocumentAsync("Blood Test Results", BloodsFileName, BloodsFileDisplay);
            if (bloodsDocument != null)
            {
                uploadedDocuments.Add(bloodsDocument);
            }
        }

        private async void UploadOther_Click(object sender, RoutedEventArgs e)
        {
            var document = await PickAndDisplayDocumentAsync("Other Document", null, null);
            if (document != null)
            {
                otherDocuments.Add(document);
                uploadedDocuments.Add(document);
                OtherDocumentsList.ItemsSource = otherDocuments;
                OtherDocumentsList.Visibility = Visibility.Visible;
            }
        }

        // ✅ NEW: Remove handlers for specific documents
        private void RemoveReferral_Click(object sender, RoutedEventArgs e)
        {
            RemoveDocument(ref referralDocument, ReferralFileDisplay);
        }

        private void RemoveGuarantee_Click(object sender, RoutedEventArgs e)
        {
            RemoveDocument(ref guaranteeDocument, GuaranteeFileDisplay);
        }

        private void RemoveHistology_Click(object sender, RoutedEventArgs e)
        {
            RemoveDocument(ref histologyDocument, HistologyFileDisplay);
        }

        private void RemoveRadiology_Click(object sender, RoutedEventArgs e)
        {
            RemoveDocument(ref radiologyDocument, RadiologyFileDisplay);
        }

        private void RemoveBloods_Click(object sender, RoutedEventArgs e)
        {
            RemoveDocument(ref bloodsDocument, BloodsFileDisplay);
        }

        private void RemoveOtherDocument_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is DocumentItem doc)
            {
                otherDocuments.Remove(doc);
                uploadedDocuments.Remove(doc);

                if (otherDocuments.Count == 0)
                {
                    OtherDocumentsList.Visibility = Visibility.Collapsed;
                }
            }
        }

        // ✅ NEW: Helper method to pick and display a document
        private async Task<DocumentItem> PickAndDisplayDocumentAsync(string documentType, TextBlock fileNameDisplay, Border fileDisplayBorder)
        {
            try
            {
                FileOpenPicker openPicker = new FileOpenPicker();
                openPicker.ViewMode = PickerViewMode.List;
                openPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
                openPicker.FileTypeFilter.Add(".pdf");
                openPicker.FileTypeFilter.Add(".jpg");
                openPicker.FileTypeFilter.Add(".jpeg");
                openPicker.FileTypeFilter.Add(".png");
                openPicker.FileTypeFilter.Add(".docx");
                openPicker.FileTypeFilter.Add(".doc");

                var app = App.Current as App;
                var mainWindow = app?.MainWindow;

                if (mainWindow != null)
                {
                    IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                    WinRT.Interop.InitializeWithWindow.Initialize(openPicker, hwnd);
                }

                StorageFile file = await openPicker.PickSingleFileAsync();
                if (file != null)
                {
                    var properties = await file.GetBasicPropertiesAsync();
                    if (properties.Size > 25 * 1024 * 1024)
                    {
                        await ShowError($"File '{file.Name}' is too large ({properties.Size / 1024.0 / 1024.0:F2} MB). Maximum size is 25MB.");
                        return null;
                    }

                    var newDoc = new DocumentItem
                    {
                        FileName = file.Name,
                        FilePath = file.Path,
                        FileReference = file,
                        DocumentType = documentType
                    };

                    if (fileNameDisplay != null && fileDisplayBorder != null)
                    {
                        fileNameDisplay.Text = file.Name;
                        fileDisplayBorder.Visibility = Visibility.Visible;
                    }

                    System.Diagnostics.Debug.WriteLine($"✅ Selected {documentType}: {file.Name}");
                    return newDoc;
                }
            }
            catch (Exception ex)
            {
                await ShowError($"Error selecting file: {ex.Message}");
            }

            return null;
        }

        // ✅ NEW: Helper method to remove a document
        private void RemoveDocument(ref DocumentItem document, Border fileDisplayBorder)
        {
            if (document != null)
            {
                uploadedDocuments.Remove(document);
                document = null;
                fileDisplayBorder.Visibility = Visibility.Collapsed;
            }
        }

        // Legacy document upload method (kept for backward compatibility)
        //private async void UploadDocument_Click(object sender, RoutedEventArgs e)
        //{
        //    try
        //    {
        //        FileOpenPicker openPicker = new FileOpenPicker();
        //        openPicker.ViewMode = PickerViewMode.List;
        //        openPicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        //        openPicker.FileTypeFilter.Add(".pdf");
        //        openPicker.FileTypeFilter.Add(".jpg");
        //        openPicker.FileTypeFilter.Add(".jpeg");
        //        openPicker.FileTypeFilter.Add(".png");
        //        openPicker.FileTypeFilter.Add(".docx");

        //        var app = App.Current as App;
        //        var mainWindow = app?.MainWindow;

        //        if (mainWindow != null)
        //        {
        //            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
        //            WinRT.Interop.InitializeWithWindow.Initialize(openPicker, hwnd);
        //        }
        //        else
        //        {
        //            await ShowError("Unable to access main window for file picker.");
        //            return;
        //        }

        //        StorageFile file = await openPicker.PickSingleFileAsync();
        //        if (file != null)
        //        {
        //            var properties = await file.GetBasicPropertiesAsync();
        //            if (properties.Size > 25 * 1024 * 1024)
        //            {
        //                await ShowError($"File '{file.Name}' is too large ({properties.Size / 1024.0 / 1024.0:F2} MB). Maximum size is 25MB.");
        //                return;
        //            }

        //            DocumentItem newDoc = new DocumentItem
        //            {
        //                FileName = file.Name,
        //                FilePath = file.Path,
        //                FileReference = file
        //            };

        //            uploadedDocuments.Add(newDoc);
        //            SelectedFileTextBlock.Text = "Files selected: " + uploadedDocuments.Count;
        //        }
        //    }
        //    catch (Exception ex)
        //    {
        //        await ShowError($"Error opening file picker: {ex.Message}");
        //    }
        //}

        //private void RemoveDocument_Click(object sender, RoutedEventArgs e)
        //{
        //    if (sender is Button button && button.DataContext is DocumentItem documentItem)
        //    {
        //        uploadedDocuments.Remove(documentItem);
        //        SelectedFileTextBlock.Text = "Files selected: " + uploadedDocuments.Count;
        //    }
        //}

        #endregion

        #region Signature Methods

        private void ClearSignature_Click(object sender, RoutedEventArgs e)
        {
            SignatureInitialsTextBox.Text = string.Empty;
        }

        #endregion

        #region Save Methods

        private async void SaveDraftButton_Click(object sender, RoutedEventArgs e)
        {
            await SavePatientDataAsync(true);
        }

        private async void CompleteRegistration_Click(object sender, RoutedEventArgs e)
        {
            if (await FinalValidationAsync())
            {
                await SavePatientDataAsync(false);
                await ShowRegistrationCompleteDialogAsync();
            }
        }

        private async void SubmitButton_Click(object sender, RoutedEventArgs e)
        {
            if (await FinalValidationAsync())
            {
                await SavePatientDataAsync(false);
                await ShowRegistrationCompleteDialogAsync();
            }
        }

        private async Task<bool> FinalValidationAsync()
        {
            try
            {
                if (TreatmentConsentCheckBox?.IsChecked != true ||
                    PrivacyPolicyCheckBox?.IsChecked != true)
                {
                    var dialog = new ContentDialog
                    {
                        Title = "Consent Required",
                        Content = "Please check all consent boxes to proceed.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await dialog.ShowAsync();
                    return false;
                }

                if (string.IsNullOrWhiteSpace(SignatureInitialsTextBox?.Text))
                {
                    var dialog = new ContentDialog
                    {
                        Title = "Signature Required",
                        Content = "Signature initials are required. Please enter your initials.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await dialog.ShowAsync();
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                var dialog = new ContentDialog
                {
                    Title = "Error",
                    Content = $"Error during validation: {ex.Message}",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await dialog.ShowAsync();
                return false;
            }
        }

        #endregion

        #region Enhanced Authentication Integration

        private AuthUser GetCurrentUser()
        {
            try
            {
                var currentUser = AuthManager.CurrentUser;

                if (currentUser == null)
                {
                    System.Diagnostics.Debug.WriteLine("No authenticated user found via AuthManager");
                    return null;
                }

                System.Diagnostics.Debug.WriteLine($"Current user: {currentUser.Email} ({currentUser.Role})");
                return currentUser;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting current user: {ex.Message}");
                return null;
            }
        }

        private async Task<string> GetAuthTokenAsync()
        {
            try
            {
                System.Diagnostics.Debug.WriteLine("Attempting to get auth token...");

                if (!AuthManager.IsAuthenticated)
                {
                    System.Diagnostics.Debug.WriteLine("User is not authenticated via AuthManager");
                    return null;
                }

                var currentUser = GetCurrentUser();
                if (currentUser == null)
                {
                    System.Diagnostics.Debug.WriteLine("Current user is null");
                    return null;
                }

                System.Diagnostics.Debug.WriteLine($"Current user: {currentUser.Email} ({currentUser.Role})");

                string token = await AuthManager.GetIdTokenAsync();

                if (string.IsNullOrEmpty(token))
                {
                    System.Diagnostics.Debug.WriteLine("Auth token is null or empty, attempting refresh...");

                    bool refreshed = await AuthManager.RefreshTokenAsync();
                    if (refreshed)
                    {
                        token = await AuthManager.GetIdTokenAsync();
                        System.Diagnostics.Debug.WriteLine(string.IsNullOrEmpty(token) ?
                            "Token refresh failed" : "Token refreshed successfully");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("Token refresh failed");
                    }
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine("Successfully retrieved auth token from AuthManager");

                    if (token.Length > 20)
                    {
                        string tokenPreview = $"{token.Substring(0, 10)}...{token.Substring(token.Length - 10)}";
                        System.Diagnostics.Debug.WriteLine($"Token preview: {tokenPreview}");
                    }
                }

                return token;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Exception getting auth token: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"Stack trace: {ex.StackTrace}");
                return null;
            }
        }

        private void SetCreatedByInfo(AuthUser user)
        {
            try
            {
                if (user == null) return;

                System.Diagnostics.Debug.WriteLine($"Setting created by info: {user.Email} ({user.Role})");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error setting created by info: {ex.Message}");
            }
        }

        private void UpdateUIWithUserInfo(AuthUser user)
        {
            try
            {
                if (user == null) return;

                System.Diagnostics.Debug.WriteLine($"Updating UI for user: {user.DisplayName}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating UI with user info: {ex.Message}");
            }
        }

        private async void ShowUnauthorizedMessage()
        {
            try
            {
                var currentUser = GetCurrentUser();
                string message = "You do not have permission to add patients. Please contact your administrator.";

                if (currentUser != null)
                {
                    message = $"Your account ({currentUser.Email}) with role '{currentUser.Role}' does not have permission to add patients.\n\nPlease contact your administrator to request access.";
                }

                var dialog = new ContentDialog
                {
                    Title = "Access Denied",
                    Content = message,
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };

                await dialog.ShowAsync();
                Frame.GoBack();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error showing unauthorized message: {ex.Message}");
                Frame.GoBack();
            }
        }

        private PatientRecordItem CreatePatientRecord(bool isDraft)
        {
            try
            {
                var currentUser = GetCurrentUser();

                var patient = new PatientRecordItem
                {
                    PatientId = patientId,
                    FirstName = FirstNameTextBox?.Text ?? "",
                    LastName = LastNameTextBox?.Text ?? "",
                    DateOfBirth = DateOfBirthPicker?.Date.DateTime ?? DateTime.Now,
                    Gender = (GenderComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    MaritalStatus = (MaritalStatusComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    NationalId = NationalIdTextBox?.Text ?? "",
                    Phone = PhoneTextBox?.Text ?? "",
                    Email = EmailTextBox?.Text ?? "",
                    AddressLine1 = AddressLine1TextBox?.Text ?? "",
                    AddressLine2 = AddressLine2TextBox?.Text ?? "",

                    EmergencyContactName = EmergencyContactNameTextBox?.Text ?? "",
                    EmergencyContactPhone = EmergencyContactPhoneTextBox?.Text ?? "",
                    EmergencyContactRelationship = EmergencyContactRelationshipTextBox?.Text ?? "",

                    InsuranceProvider = InsuranceProviderTextBox?.Text ?? "",
                    PolicyNumber = PolicyNumberTextBox?.Text ?? "",
                    GroupNumber = GroupNumberTextBox?.Text ?? "",

                    Medications = MedicationsTextBox?.Text ?? "",
                    Allergies = AllergiesTextBox?.Text ?? "",
                    PastSurgeries = SurgeriesTextBox?.Text ?? "",
                    FamilyHistory = FamilyHistoryTextBox?.Text ?? "",
                    OtherConditions = OtherConditionsTextBox?.Text ?? "",

                    SmokingStatus = (SmokingStatusComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    SmokingType = SmokingTypeTextBox?.Text ?? "",
                    SmokingFrequency = SmokingFrequencyTextBox?.Text ?? "",
                    LastSmoked = LastSmokedTextBox?.Text ?? "",

                    AlcoholConsumption = (AlcoholComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    AlcoholType = AlcoholTypeTextBox?.Text ?? "",
                    AlcoholFrequency = AlcoholFrequencyTextBox?.Text ?? "",
                    AlcoholDaysPerWeek = AlcoholDaysPerWeekTextBox?.Text ?? "",

                    DrugUse = (DrugUseComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    DrugTypes = DrugTypesTextBox?.Text ?? "",
                    DrugFrequency = DrugFrequencyTextBox?.Text ?? "",
                    DrugLastUsed = DrugLastUsedTextBox?.Text ?? "",

                    ExerciseFrequency = (ExerciseComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString(),
                    ExerciseType = ExerciseTypeTextBox?.Text ?? "",

                    Occupation = OccupationTextBox?.Text ?? "",
                    LifestyleNotes = LifestyleNotesTextBox?.Text ?? "",

                    PrimaryComplaint = PrimaryComplaintTextBox?.Text ?? "",
                    OnsetDate = OnsetDatePicker?.Date.DateTime ?? DateTime.Now,
                    Severity = GetSeverityFromSymptoms(),
                    PreviousTreatment = PreviousTreatmentTextBox?.Text ?? "",
                    AdditionalNotes = AdditionalNotesTextBox?.Text ?? "",

                    IsDraft = isDraft,
                    CreatedDate = DateTime.Now,
                    LastUpdated = DateTime.Now,
                    SignatureInitials = SignatureInitialsTextBox?.Text ?? "",

                    MedicalConditions = new List<string>(),
                    Symptoms = new List<string>(),
                    Documents = new List<string>()
                };

                if (currentUser != null)
                {
                    patient.UserId = currentUser.UserId;
                    patient.CreatedByUserId = currentUser.UserId;
                    patient.CreatedBy = currentUser.UserId;
                    patient.CreatedByEmail = currentUser.Email;
                    patient.CreatedByRole = currentUser.Role.ToString();

                    System.Diagnostics.Debug.WriteLine($"Patient record audit trail set for: {currentUser.Email} ({currentUser.Role})");
                }
                else
                {
                    patient.UserId = "unknown_user";
                    patient.CreatedByUserId = "unknown_user";
                    patient.CreatedBy = "unknown_user";
                    patient.CreatedByEmail = "";
                    patient.CreatedByRole = "unknown";

                    System.Diagnostics.Debug.WriteLine("No current user found - using fallback audit values");
                }

                return patient;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error creating patient record: {ex.Message}");
                throw;
            }
        }

        private int GetSeverityFromSymptoms()
        {
            try
            {
                var severityValues = new List<int>();

                if (FeverCheckBox?.IsChecked == true && FeverSeverityComboBox?.SelectedItem != null)
                {
                    if (int.TryParse((FeverSeverityComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int fever))
                        severityValues.Add(fever);
                }

                if (HeadacheCheckBox?.IsChecked == true && HeadacheSeverityComboBox?.SelectedItem != null)
                {
                    if (int.TryParse((HeadacheSeverityComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int headache))
                        severityValues.Add(headache);
                }

                if (ChestPainCheckBox?.IsChecked == true && ChestPainSeverityComboBox?.SelectedItem != null)
                {
                    if (int.TryParse((ChestPainSeverityComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int chestPain))
                        severityValues.Add(chestPain);
                }

                if (AbdominalPainCheckBox?.IsChecked == true && AbdominalPainSeverityComboBox?.SelectedItem != null)
                {
                    if (int.TryParse((AbdominalPainSeverityComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString(), out int abdominal))
                        severityValues.Add(abdominal);
                }

                return severityValues.Count > 0 ? (int)severityValues.Average() : 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error calculating severity from symptoms: {ex.Message}");
                return 0;
            }
        }

        private async Task<bool> ValidateCurrentSession()
        {
            try
            {
                bool isValid = await AuthManager.EnsureValidTokenAsync();

                if (!isValid)
                {
                    System.Diagnostics.Debug.WriteLine("Session validation failed");
                    await ShowTokenExpiredDialog();
                    Frame.Navigate(typeof(MainWindow));
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error validating session: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Save Patient Data

      
        private void ShowProgressOverlay()
        {
            ProgressOverlay.Visibility = Visibility.Visible;
        }

        private void HideProgressOverlay()
        {
            ProgressOverlay.Visibility = Visibility.Collapsed;
        }

        private void UpdateProgress(int percentage, string status, string detail = "")
        {
            SaveProgressBar.Value = percentage;
            ProgressPercentageText.Text = $"{percentage}%";
            ProgressStatusText.Text = status;
            ProgressDetailText.Text = detail;

            System.Diagnostics.Debug.WriteLine($"Progress: {percentage}% - {status}");
        }

        private async Task<DocumentUploadResult> UploadDocumentsWithProgressAsync(string patientId, string authToken)
        {
            var result = new DocumentUploadResult
            {
                SuccessfulUploads = new List<string>(),
                FailedUploads = new List<string>(),
                TotalDocuments = uploadedDocuments?.Count ?? 0,
                DocumentIds = new List<string>() // ✅ NEW: Store Firestore document IDs
            };

            if (uploadedDocuments == null || uploadedDocuments.Count == 0)
            {
                System.Diagnostics.Debug.WriteLine("📄 No documents to upload");
                return result;
            }

            int uploadedCount = 0;
            int baseProgress = 70;
            int progressRange = 15;

            foreach (var document in uploadedDocuments)
            {
                try
                {
                    uploadedCount++;
                    int currentProgress = baseProgress + (uploadedCount * progressRange / result.TotalDocuments);
                    UpdateProgress(currentProgress,
                        $"Uploading documents... ({uploadedCount}/{result.TotalDocuments})",
                        document.FileName);

                    if (document?.FileReference == null)
                    {
                        result.FailedUploads.Add(document?.FileName ?? "Unknown file");
                        continue;
                    }

                    var fileProperties = await document.FileReference.GetBasicPropertiesAsync();
                    const long maxFileSize = 25 * 1024 * 1024;

                    if (fileProperties.Size > maxFileSize)
                    {
                        result.FailedUploads.Add($"{document.FileName} (too large)");
                        continue;
                    }

                    // ✅ NEW: Upload with Firestore metadata
                    var uploadResult = await _firebaseService.UploadDocumentWithMetadataAsync(
                        document.FileReference,
                        patientId,
                        document.DocumentType ?? "Other Document",
                        authToken
                    );

                    if (uploadResult.Success)
                    {
                        result.SuccessfulUploads.Add(uploadResult.DownloadUrl);
                        result.DocumentIds.Add(uploadResult.DocumentId);
                        System.Diagnostics.Debug.WriteLine($"✅ Uploaded {document.FileName} with metadata (ID: {uploadResult.DocumentId})");
                    }
                    else
                    {
                        result.FailedUploads.Add($"{document.FileName} ({uploadResult.ErrorMessage})");
                        System.Diagnostics.Debug.WriteLine($"❌ Failed to upload {document.FileName}: {uploadResult.ErrorMessage}");
                    }

                    await Task.Delay(100);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"❌ Exception uploading {document?.FileName}: {ex.Message}");
                    result.FailedUploads.Add(document?.FileName ?? "Unknown file");
                }
            }

            return result;
        }

        /// <summary>
        /// ✅ UPDATED: Upload profile photo with Firestore metadata
        /// </summary>
        private async Task<string> UploadProfilePhotoAsync(string patientId, string authToken)
        {
            try
            {
                if (selectedProfilePhoto == null)
                {
                    System.Diagnostics.Debug.WriteLine("ℹ️ No profile photo to upload");
                    return null;
                }

                System.Diagnostics.Debug.WriteLine($"📸 Uploading profile photo: {selectedProfilePhoto.Name}");

                // ✅ NEW: Upload with Firestore metadata
                var uploadResult = await _firebaseService.UploadProfilePhotoWithMetadataAsync(
                    selectedProfilePhoto,
                    patientId,
                    authToken
                );

                if (uploadResult.Success)
                {
                    System.Diagnostics.Debug.WriteLine($"✅ Profile photo uploaded with metadata");
                    return uploadResult.DownloadUrl;
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"❌ Profile photo upload failed: {uploadResult.ErrorMessage}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ Exception uploading profile photo: {ex.Message}");
                return null;
            }
        }

        private async Task ShowEnhancedSaveResults(bool firestoreSaveSuccessful, bool localSaveSuccessful,
            PatientRecordItem patient, DocumentUploadResult uploadResults, AuthUser currentUser, bool profilePhotoUploaded)
        {
            var title = "Patient Record Save Results";
            var messageBuilder = new StringBuilder();

            messageBuilder.AppendLine($"Patient: {patient.FirstName} {patient.LastName}");
            messageBuilder.AppendLine($"Patient ID: {patient.PatientId}");

            if (currentUser != null)
            {
                messageBuilder.AppendLine($"Saved by: {currentUser.DisplayName} ({currentUser.Role})");
            }

            messageBuilder.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            messageBuilder.AppendLine();

            messageBuilder.AppendLine("STEP 1 - Patient Data:");
            if (firestoreSaveSuccessful)
            {
                messageBuilder.AppendLine("✅ Successfully saved to cloud database (Firestore)");
            }
            else
            {
                messageBuilder.AppendLine("❌ Failed to save to cloud database");
            }

            messageBuilder.AppendLine("\nSTEP 2 - Profile Photo:");
            if (selectedProfilePhoto != null)
            {
                if (profilePhotoUploaded)
                {
                    messageBuilder.AppendLine($"✅ Profile photo uploaded successfully");
                }
                else
                {
                    messageBuilder.AppendLine($"❌ Failed to upload profile photo");
                }
            }
            else
            {
                messageBuilder.AppendLine("ℹ️ No profile photo selected");
            }

            messageBuilder.AppendLine("\nSTEP 3 - Document Upload:");
            if (uploadResults.TotalDocuments > 0)
            {
                if (uploadResults.SuccessfulUploads.Count == uploadResults.TotalDocuments)
                {
                    messageBuilder.AppendLine($"✅ All {uploadResults.TotalDocuments} document(s) uploaded to Firebase Storage");
                }
                else if (uploadResults.SuccessfulUploads.Count > 0)
                {
                    messageBuilder.AppendLine($"⚠️ {uploadResults.SuccessfulUploads.Count} of {uploadResults.TotalDocuments} document(s) uploaded");
                    messageBuilder.AppendLine("❌ Failed uploads:");
                    foreach (var failedDoc in uploadResults.FailedUploads)
                    {
                        messageBuilder.AppendLine($"   • {failedDoc}");
                    }
                }
                else
                {
                    messageBuilder.AppendLine($"❌ All {uploadResults.TotalDocuments} document(s) failed to upload");
                }
            }
            else
            {
                messageBuilder.AppendLine("ℹ️ No documents to upload");
            }

            messageBuilder.AppendLine("\nSTEP 4 - Local Backup:");
            if (localSaveSuccessful)
            {
                messageBuilder.AppendLine("✅ Successfully saved locally");
            }
            else
            {
                messageBuilder.AppendLine("❌ Failed to save locally");
            }

            messageBuilder.AppendLine();

            bool allMediaUploaded = (selectedProfilePhoto == null || profilePhotoUploaded) &&
                                   (uploadResults.TotalDocuments == 0 || uploadResults.SuccessfulUploads.Count == uploadResults.TotalDocuments);

            if (firestoreSaveSuccessful && allMediaUploaded)
            {
                messageBuilder.AppendLine("🎉 Patient record fully saved and synchronized!");
                title = "Save Successful";
            }
            else if (firestoreSaveSuccessful)
            {
                messageBuilder.AppendLine("⚠️ Patient data saved but some issues with media files.");
                title = "Save Partially Successful";
            }
            else
            {
                messageBuilder.AppendLine("❌ Save failed completely. Please try again.");
                title = "Save Failed";
            }

            var dialog = new ContentDialog
            {
                Title = title,
                Content = messageBuilder.ToString(),
                CloseButtonText = "OK",
                XamlRoot = this.XamlRoot
            };

            await dialog.ShowAsync();
        }

        private async Task SavePatientDataLocallyAsync(PatientRecordItem patient)
        {
            patientDatabaseFolder = await GetPatientDatabaseFolderAsync();

            StorageFolder patientFolder = await patientDatabaseFolder.CreateFolderAsync(
                patient.PatientId,
                CreationCollisionOption.ReplaceExisting);

            StorageFolder documentsFolder = await patientFolder.CreateFolderAsync("Documents", CreationCollisionOption.OpenIfExists);
            StorageFolder imagesFolder = await patientFolder.CreateFolderAsync("Images", CreationCollisionOption.OpenIfExists);

            if (ProfileImage?.Source is BitmapImage bitmapImage && bitmapImage.UriSource != null)
            {
                try
                {
                    StorageFile profileImageFile = await imagesFolder.CreateFileAsync("profile_image.jpg", CreationCollisionOption.ReplaceExisting);
                    patient.ProfileImagePath = profileImageFile.Path;
                    System.Diagnostics.Debug.WriteLine("✅ Profile image saved locally");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"⚠️ Error saving profile image: {ex.Message}");
                }
            }

            if (uploadedDocuments != null && uploadedDocuments.Count > 0)
            {
                System.Diagnostics.Debug.WriteLine($"📄 Saving {uploadedDocuments.Count} documents...");

                foreach (DocumentItem doc in uploadedDocuments)
                {
                    try
                    {
                        if (doc?.FileReference != null)
                        {
                            StorageFile destinationFile = await doc.FileReference.CopyAsync(documentsFolder, doc.FileName, NameCollisionOption.GenerateUniqueName);
                            patient.Documents.Add(destinationFile.Name);
                            System.Diagnostics.Debug.WriteLine($"✅ Document saved: {destinationFile.Name}");
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"⚠️ Error copying document {doc?.FileName}: {ex.Message}");
                    }
                }
            }

            await SavePatientDataToTextFileAsync(patientFolder, patient);
            await SavePatientDataToJsonFileAsync(patientFolder, patient);
            await SavePatientSummaryAsync(patientFolder, patient);
            await UpdatePatientIndexAsync(patient);

            System.Diagnostics.Debug.WriteLine($"✅ All local files saved for patient {patient.PatientId}");
        }

        private async Task SavePatientDataAsync(bool isDraft)
        {
            try
            {
                ShowProgressOverlay();
                UpdateProgress(0, "Preparing patient data...");

                System.Diagnostics.Debug.WriteLine("=== ENHANCED PATIENT SAVE PROCESS (WITH FIRESTORE METADATA) ===");

                UpdateProgress(5, "Verifying authentication...");
                if (!await ValidateCurrentSession())
                {
                    HideProgressOverlay();
                    System.Diagnostics.Debug.WriteLine("Session validation failed during save");
                    return;
                }

                var currentUser = GetCurrentUser();
                if (currentUser == null)
                {
                    HideProgressOverlay();
                    await ShowError("Unable to save: User session is no longer valid. Please log in again.");
                    return;
                }

                UpdateProgress(10, "Retrieving authentication token...");
                string authToken = await GetAuthTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    HideProgressOverlay();
                    await ShowError("Unable to save: Authentication token is not available. Please log in again.");
                    return;
                }

                UpdateProgress(15, "Creating patient record...");
                PatientRecordItem patient = CreatePatientRecord(isDraft);
                AddMedicalConditionsAndSymptoms(patient);

                // ✅ IMPORTANT: Don't add document URLs to patient record anymore
                // Documents are now tracked in Firestore subcollection
                patient.Documents = new List<string>();
                patient.ProfileImagePath = "";

                System.Diagnostics.Debug.WriteLine($"Created patient record for: {patient.FirstName} {patient.LastName} (ID: {patient.PatientId})");
                await Task.Delay(500);

                UpdateProgress(25, "Saving patient data to cloud database...");
                bool firestoreSaveSuccessful = await _firebaseService.SavePatientToFirebaseAsync(patient, authToken);

                if (!firestoreSaveSuccessful)
                {
                    HideProgressOverlay();
                    System.Diagnostics.Debug.WriteLine($"Failed to save patient {patient.PatientId} to Firestore - ABORTING");
                    var errorDialog = new ContentDialog
                    {
                        Title = "Save Failed",
                        Content = "Failed to save patient data to the database. Please check your connection and try again.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };
                    await errorDialog.ShowAsync();
                    return;
                }

                UpdateProgress(40, "Patient data saved successfully!");
                System.Diagnostics.Debug.WriteLine($"Patient {patient.PatientId} successfully saved to Firestore");
                await Task.Delay(500);

                UpdateProgress(50, "Processing profile photo...");
                bool profilePhotoUploaded = false;
                if (selectedProfilePhoto != null)
                {
                    UpdateProgress(55, "Uploading profile photo with metadata...");
                    profilePhotoUrl = await UploadProfilePhotoAsync(patient.PatientId, authToken);
                    if (!string.IsNullOrEmpty(profilePhotoUrl))
                    {
                        patient.ProfileImagePath = profilePhotoUrl;
                        profilePhotoUploaded = true;
                        UpdateProgress(65, "Profile photo uploaded!");
                        System.Diagnostics.Debug.WriteLine($"✅ Profile photo uploaded: {profilePhotoUrl}");

                        // ✅ Update patient record with profile photo URL
                        var updateFields = new Dictionary<string, object>
                        {
                            ["profileImagePath"] = profilePhotoUrl,
                            ["lastUpdated"] = DateTime.Now
                        };
                        await _firebaseService.UpdatePatientAsync(authToken, patient.PatientId, updateFields);
                    }
                    else
                    {
                        UpdateProgress(65, "Profile photo upload failed");
                        System.Diagnostics.Debug.WriteLine("⚠️ Failed to upload profile photo");
                    }
                }
                else
                {
                    UpdateProgress(65, "No profile photo to upload");
                    System.Diagnostics.Debug.WriteLine("ℹ️ No profile photo selected");
                }
                await Task.Delay(300);

                UpdateProgress(70, "Uploading documents with metadata...");
                var uploadResults = await UploadDocumentsWithProgressAsync(patient.PatientId, authToken);

                // ✅ Documents are now tracked in Firestore subcollection automatically
                // No need to update patient record with document URLs
                if (uploadResults.SuccessfulUploads.Count > 0)
                {
                    UpdateProgress(85, $"Successfully uploaded {uploadResults.SuccessfulUploads.Count} documents!");
                    System.Diagnostics.Debug.WriteLine($"✅ {uploadResults.SuccessfulUploads.Count} documents saved with Firestore metadata");
                }
                await Task.Delay(300);

                UpdateProgress(95, "Creating local backup...");
                bool localSaveSuccessful = false;
                try
                {
                    await SavePatientDataLocallyAsync(patient);
                    localSaveSuccessful = true;
                    System.Diagnostics.Debug.WriteLine("✅ Local save successful");
                }
                catch (Exception localEx)
                {
                    System.Diagnostics.Debug.WriteLine($"❌ Local save failed: {localEx.Message}");
                }

                UpdateProgress(100, "Save complete!");
                await Task.Delay(800);

                HideProgressOverlay();
                await ShowEnhancedSaveResults(firestoreSaveSuccessful, localSaveSuccessful, patient, uploadResults, currentUser, profilePhotoUploaded);

                System.Diagnostics.Debug.WriteLine("=== ENHANCED PATIENT SAVE PROCESS COMPLETED (WITH METADATA) ===");
            }
            catch (Exception ex)
            {
                HideProgressOverlay();
                System.Diagnostics.Debug.WriteLine($"❌ Critical error in SavePatientDataAsync: {ex.Message}");
                var errorDialog = new ContentDialog
                {
                    Title = "Save Error",
                    Content = $"An unexpected error occurred while saving the patient record:\n\n{ex.Message}",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await errorDialog.ShowAsync();
            }
        }
        private async Task ShowTokenExpiredDialog()
        {
            var dialog = new ContentDialog
            {
                Title = "Session Expired",
                Content = "Your session has expired. Please log in again.",
                CloseButtonText = "OK",
                XamlRoot = this.XamlRoot
            };
            await dialog.ShowAsync();
        }

        private async Task SavePatientDataToTextFileAsync(StorageFolder patientFolder, PatientRecordItem patient)
        {
            try
            {
                StorageFile textFile = await patientFolder.CreateFileAsync("patient_record.txt", CreationCollisionOption.ReplaceExisting);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== PATIENT MEDICAL RECORD ===");
                sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Status: {(patient.IsDraft ? "DRAFT" : "COMPLETE")}");
                sb.AppendLine();

                sb.AppendLine("=== PERSONAL INFORMATION ===");
                sb.AppendLine($"Patient ID: {patient.PatientId}");
                sb.AppendLine($"Name: {patient.FirstName} {patient.LastName}");
                sb.AppendLine($"Date of Birth: {patient.DateOfBirth:yyyy-MM-dd}");
                sb.AppendLine($"Age: {DateTime.Now.Year - patient.DateOfBirth.Year}");
                sb.AppendLine($"Gender: {patient.Gender ?? "Not specified"}");
                sb.AppendLine($"Marital Status: {patient.MaritalStatus ?? "Not specified"}");
                sb.AppendLine();

                sb.AppendLine("=== CONTACT INFORMATION ===");
                sb.AppendLine($"Phone: {patient.Phone}");
                sb.AppendLine($"Email: {patient.Email ?? "Not provided"}");
                sb.AppendLine($"Address: {patient.AddressLine1}");
                if (!string.IsNullOrWhiteSpace(patient.AddressLine2))
                    sb.AppendLine($"         {patient.AddressLine2}");
                sb.AppendLine();

                if (!string.IsNullOrWhiteSpace(patient.EmergencyContactName))
                {
                    sb.AppendLine("=== EMERGENCY CONTACT ===");
                    sb.AppendLine($"Name: {patient.EmergencyContactName}");
                    sb.AppendLine($"Phone: {patient.EmergencyContactPhone}");
                    sb.AppendLine($"Relationship: {patient.EmergencyContactRelationship}");
                    sb.AppendLine();
                }

                if (!string.IsNullOrWhiteSpace(patient.InsuranceProvider))
                {
                    sb.AppendLine("=== INSURANCE INFORMATION ===");
                    sb.AppendLine($"Provider: {patient.InsuranceProvider}");
                    sb.AppendLine($"Policy Number: {patient.PolicyNumber}");
                    sb.AppendLine($"Group Number: {patient.GroupNumber}");
                    sb.AppendLine();
                }

                sb.AppendLine("=== MEDICAL HISTORY ===");
                if (!string.IsNullOrWhiteSpace(patient.Medications))
                    sb.AppendLine($"Current Medications:\n{patient.Medications}");
                if (!string.IsNullOrWhiteSpace(patient.Allergies))
                    sb.AppendLine($"Allergies:\n{patient.Allergies}");
                if (!string.IsNullOrWhiteSpace(patient.PastSurgeries))
                    sb.AppendLine($"Past Surgeries:\n{patient.PastSurgeries}");
                if (!string.IsNullOrWhiteSpace(patient.FamilyHistory))
                    sb.AppendLine($"Family History:\n{patient.FamilyHistory}");

                if (patient.MedicalConditions?.Count > 0)
                {
                    sb.AppendLine("Medical Conditions:");
                    foreach (string condition in patient.MedicalConditions)
                        sb.AppendLine($"  - {condition}");
                }

                if (!string.IsNullOrWhiteSpace(patient.OtherConditions))
                    sb.AppendLine($"Other Conditions:\n{patient.OtherConditions}");
                sb.AppendLine();

                sb.AppendLine("=== LIFESTYLE INFORMATION ===");

                sb.AppendLine("SMOKING HISTORY:");
                sb.AppendLine($"Status: {patient.SmokingStatus ?? "Not specified"}");
                if (!string.IsNullOrWhiteSpace(patient.SmokingType))
                    sb.AppendLine($"Type: {patient.SmokingType}");
                if (!string.IsNullOrWhiteSpace(patient.SmokingFrequency))
                    sb.AppendLine($"Frequency: {patient.SmokingFrequency}");
                if (!string.IsNullOrWhiteSpace(patient.LastSmoked))
                    sb.AppendLine($"Last Smoked: {patient.LastSmoked}");
                sb.AppendLine();

                sb.AppendLine("ALCOHOL CONSUMPTION:");
                sb.AppendLine($"Status: {patient.AlcoholConsumption ?? "Not specified"}");
                if (!string.IsNullOrWhiteSpace(patient.AlcoholType))
                    sb.AppendLine($"Type: {patient.AlcoholType}");
                if (!string.IsNullOrWhiteSpace(patient.AlcoholFrequency))
                    sb.AppendLine($"Drinks Per Day: {patient.AlcoholFrequency}");
                if (!string.IsNullOrWhiteSpace(patient.AlcoholDaysPerWeek))
                    sb.AppendLine($"Days Per Week: {patient.AlcoholDaysPerWeek}");
                sb.AppendLine();

                sb.AppendLine("RECREATIONAL DRUG USE:");
                sb.AppendLine($"Status: {patient.DrugUse ?? "Not specified"}");
                if (!string.IsNullOrWhiteSpace(patient.DrugTypes))
                    sb.AppendLine($"Types: {patient.DrugTypes}");
                if (!string.IsNullOrWhiteSpace(patient.DrugFrequency))
                    sb.AppendLine($"Frequency: {patient.DrugFrequency}");
                if (!string.IsNullOrWhiteSpace(patient.DrugLastUsed))
                    sb.AppendLine($"Last Used: {patient.DrugLastUsed}");
                sb.AppendLine();

                sb.AppendLine("EXERCISE & PHYSICAL ACTIVITY:");
                sb.AppendLine($"Frequency: {patient.ExerciseFrequency ?? "Not specified"}");
                if (!string.IsNullOrWhiteSpace(patient.ExerciseType))
                    sb.AppendLine($"Type: {patient.ExerciseType}");
                sb.AppendLine();

                sb.AppendLine($"Occupation: {patient.Occupation ?? "Not specified"}");
                if (!string.IsNullOrWhiteSpace(patient.LifestyleNotes))
                    sb.AppendLine($"Lifestyle Notes:\n{patient.LifestyleNotes}");
                sb.AppendLine();

                sb.AppendLine("=== CURRENT COMPLAINTS ===");
                sb.AppendLine($"Primary Complaint: {patient.PrimaryComplaint}");
                sb.AppendLine($"Onset Date: {patient.OnsetDate:yyyy-MM-dd}");
                sb.AppendLine($"Severity: {patient.Severity}/10");

                if (patient.Symptoms?.Count > 0)
                {
                    sb.AppendLine("Associated Symptoms:");
                    foreach (string symptom in patient.Symptoms)
                        sb.AppendLine($"  - {symptom}");
                }

                if (!string.IsNullOrWhiteSpace(patient.PreviousTreatment))
                    sb.AppendLine($"Previous Treatment:\n{patient.PreviousTreatment}");
                if (!string.IsNullOrWhiteSpace(patient.AdditionalNotes))
                    sb.AppendLine($"Additional Notes:\n{patient.AdditionalNotes}");
                sb.AppendLine();

                if (patient.Documents?.Count > 0)
                {
                    sb.AppendLine("=== UPLOADED DOCUMENTS ===");
                    foreach (string document in patient.Documents)
                        sb.AppendLine($"  - {document}");
                    sb.AppendLine();
                }

                sb.AppendLine("=== CONSENT AND SIGNATURE ===");
                sb.AppendLine($"Digital Signature Initials: {patient.SignatureInitials}");
                sb.AppendLine($"Record Created: {patient.CreatedDate:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Last Updated: {patient.LastUpdated:yyyy-MM-dd HH:mm:ss}");

                await FileIO.WriteTextAsync(textFile, sb.ToString());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving text file: {ex.Message}");
            }
        }

        private async Task SavePatientDataToJsonFileAsync(StorageFolder patientFolder, PatientRecordItem patient)
        {
            try
            {
                StorageFile jsonFile = await patientFolder.CreateFileAsync("patient_data.json", CreationCollisionOption.ReplaceExisting);
                string jsonString = JsonConvert.SerializeObject(patient, Formatting.Indented);
                await FileIO.WriteTextAsync(jsonFile, jsonString);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving JSON file: {ex.Message}");
            }
        }

        private async Task SavePatientSummaryAsync(StorageFolder patientFolder, PatientRecordItem patient)
        {
            try
            {
                StorageFile summaryFile = await patientFolder.CreateFileAsync("patient_summary.txt", CreationCollisionOption.ReplaceExisting);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("=== PATIENT SUMMARY ===");
                sb.AppendLine($"ID: {patient.PatientId}");
                sb.AppendLine($"Name: {patient.FirstName} {patient.LastName}");
                sb.AppendLine($"DOB: {patient.DateOfBirth:yyyy-MM-dd} (Age: {DateTime.Now.Year - patient.DateOfBirth.Year})");
                sb.AppendLine($"Phone: {patient.Phone}");
                sb.AppendLine($"Primary Complaint: {patient.PrimaryComplaint}");
                sb.AppendLine($"Status: {(patient.IsDraft ? "DRAFT" : "COMPLETE")}");
                sb.AppendLine($"Created: {patient.CreatedDate:yyyy-MM-dd HH:mm:ss}");

                await FileIO.WriteTextAsync(summaryFile, sb.ToString());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving summary file: {ex.Message}");
            }
        }

        private async Task UpdatePatientIndexAsync(PatientRecordItem patient)
        {
            try
            {
                StorageFile indexFile = await patientDatabaseFolder.CreateFileAsync("patient_index.txt", CreationCollisionOption.OpenIfExists);

                string existingContent = "";
                try
                {
                    existingContent = await FileIO.ReadTextAsync(indexFile);
                }
                catch
                {
                }

                StringBuilder sb = new StringBuilder(existingContent);

                string indexEntry = $"{patient.PatientId}|{patient.FirstName} {patient.LastName}|{patient.DateOfBirth:yyyy-MM-dd}|{patient.Phone}|{patient.CreatedDate:yyyy-MM-dd HH:mm:ss}|{(patient.IsDraft ? "DRAFT" : "COMPLETE")}";
                sb.AppendLine(indexEntry);

                await FileIO.WriteTextAsync(indexFile, sb.ToString());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating patient index: {ex.Message}");
            }
        }

        private async Task ShowRegistrationCompleteDialogAsync()
        {
            var dialog = new ContentDialog
            {
                Title = "Registration Complete",
                Content = $"Patient record has been successfully created!\nPatient ID: {patientId}\n\nWould you like to view the patient folder?",
                PrimaryButtonText = "View Folder",
                SecondaryButtonText = "Go to Dashboard",
                XamlRoot = this.XamlRoot
            };

            ContentDialogResult result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                try
                {
                    if (patientDatabaseFolder != null)
                    {
                        StorageFolder patientFolder = await patientDatabaseFolder.GetFolderAsync(patientId);
                        await Windows.System.Launcher.LaunchFolderAsync(patientFolder);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error opening folder: {ex.Message}");
                    Frame.Navigate(typeof(DashboardPage));
                }
            }
            else
            {
                Frame.Navigate(typeof(DashboardPage));
            }
        }

        #endregion

        #region Missing Methods Implementation

        private void AddMedicalConditionsAndSymptoms(PatientRecordItem patient)
        {
            if (patient.MedicalConditions == null)
                patient.MedicalConditions = new List<string>();
            if (patient.Symptoms == null)
                patient.Symptoms = new List<string>();
        }

        private async Task<bool> UploadDocumentToFirebaseAsync(DocumentItem document, string patientId, string authToken)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine($"🔄 Uploading {document.FileName} to Firebase Storage...");

                await Task.Delay(100);

                string storagePath = $"patients/{patientId}/documents/{document.FileName}";

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"❌ Firebase Storage upload failed for {document.FileName}: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Supporting Classes
        public class DocumentUploadResult
        {
            public List<string> SuccessfulUploads { get; set; } = new List<string>();
            public List<string> FailedUploads { get; set; } = new List<string>();
            public List<string> DocumentIds { get; set; } = new List<string>(); // ✅ FIXED: Changed from object to List<string>
            public int TotalDocuments { get; set; }

            // These properties below are for single document uploads (like profile photos)
            public bool Success { get; set; }
            public string DocumentId { get; set; }
            public string DownloadUrl { get; set; }
            public string ErrorMessage { get; set; }
        }

        public class FirebaseValidationResult
        {
            public bool AuthValid { get; set; }
            public bool ProjectIdValid { get; set; }
            public bool StorageEnabled { get; set; }
            public bool IsFullyValid { get; set; }
        }

        #endregion
    }


    public class PatientRecordItem
    {
        public string CreatedBy { get; set; }
        public string NationalId { get; set; }
        public string CreatedByEmail { get; set; }
        public string CreatedByRole { get; set; }
        public string ModifiedBy { get; set; }
        public string ModifiedByEmail { get; set; }
        public DateTime? ModifiedDate { get; set; }
        public string CreatedByUserId { get; set; }
        public string UserId { get; set; }
        public string PatientId { get; set; }
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public DateTime DateOfBirth { get; set; }
        public string Gender { get; set; }
        public string MaritalStatus { get; set; }
        public string SignatureFilePath { get; set; }
        public string SignatureInitials { get; set; }
        public string ProfileImagePath { get; set; }
        public string Phone { get; set; }
        public string Email { get; set; }
        public string AddressLine1 { get; set; }
        public string AddressLine2 { get; set; }
        public string EmergencyContactName { get; set; }
        public string EmergencyContactPhone { get; set; }
        public string EmergencyContactRelationship { get; set; }
        public string InsuranceProvider { get; set; }
        public string PolicyNumber { get; set; }
        public string GroupNumber { get; set; }
        public string Medications { get; set; }
        public string Allergies { get; set; }
        public string PastSurgeries { get; set; }
        public string FamilyHistory { get; set; }
        public List<string> MedicalConditions { get; set; }
        public string OtherConditions { get; set; }
        public string SmokingStatus { get; set; }
        public string SmokingType { get; set; }
        public string SmokingFrequency { get; set; }
        public string LastSmoked { get; set; }
        public string AlcoholConsumption { get; set; }
        public string AlcoholType { get; set; }
        public string AlcoholFrequency { get; set; }
        public string AlcoholDaysPerWeek { get; set; }
        public string DrugUse { get; set; }
        public string DrugTypes { get; set; }
        public string DrugFrequency { get; set; }
        public string DrugLastUsed { get; set; }
        public string ExerciseFrequency { get; set; }
        public string ExerciseType { get; set; }
        public string Occupation { get; set; }
        public string LifestyleNotes { get; set; }
        public string PrimaryComplaint { get; set; }
        public DateTime OnsetDate { get; set; }
        public int Severity { get; set; }
        public List<string> Symptoms { get; set; }
        public string PreviousTreatment { get; set; }
        public string AdditionalNotes { get; set; }
        public bool IsDraft { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime LastUpdated { get; set; }
        public List<string> Documents { get; set; }
        public string MiddleName { get; set; }
        public string Address { get; set; }
        public string Address2 { get; set; }
        public string City { get; set; }
        public string State { get; set; }
        public string ZipCode { get; set; }
        public string MedicalHistory { get; set; }
        public string CurrentMedications { get; set; }
        public string ChiefComplaint { get; set; }
        public string FullName => $"{FirstName} {LastName}".Trim();
        public int Age => DateTime.Now.Year - DateOfBirth.Year - (DateTime.Now.DayOfYear < DateOfBirth.DayOfYear ? 1 : 0);
        public bool HasAssignedDoctor => !string.IsNullOrEmpty(PrimaryPhysician);
        public bool HasScheduledAppointment => !string.IsNullOrEmpty(AppointmentDate);
        public string PrimaryPhysician { get; set; }
        public string AssignedDoctorId { get; set; }
        public string AppointmentDate { get; set; }
        public DateTime? AppointmentDateTime { get; set; }
        public string AppointmentType { get; set; }
        public string ReferralReason { get; set; }
        public string Priority { get; set; }
        public string? ContactNumber { get; internal set; }
        public string LastActivity { get; set; }
        public object EmergencyContact { get; internal set; }
        public string? AssignmentDate { get; internal set; }
        public string fromOrigin { get; set; }
        public string FromOrigin { get; internal set; }
        public string? ReferringPhysician { get; internal set; }
        public bool RequiresAuthorization { get; internal set; }
        public object LastActivityDate { get; internal set; }
        public DateTime? lastActivityDate { get; internal set; }
        public string AssignedHandlerId { get; set; }
        public string AssignedHandlerName { get; set; }
        public DateTime? HandlerAssignedDate { get; set; }
        public string Status { get; set; } = "Awaiting Allocation";
        public string? HandlerCompletedBy { get; internal set; }
        public string IdNumber { get; internal set; }
        public string PhoneNumber { get; internal set; }
        public bool IsAccepted { get; internal set; }
        public string PatientName { get; internal set; }
        public DateTime? AcceptedDate { get; internal set; }
        public string? ReferralType { get; internal set; }
        public object AllocatedDate { get; internal set; }
        public DateTime? LastUpdate { get; internal set; }
        public string AllocatedBy { get; internal set; }
        public DateTime HandlerCompletedDate { get; internal set; }
        public string? BloodType { get; internal set; }
        public string? EmergencyContact2Name { get; internal set; }
        public string? EmergencyContact2Phone { get; internal set; }
        public string? EmergencyContact2Relationship { get; internal set; }
        public string? MemberId { get; internal set; }


    }
}