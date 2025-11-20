using EMR_Sinatech.Controls;
using EMR_Sinatech.Models;
using Google.Cloud.Firestore;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;


namespace EMR_Sinatech
{
    public sealed partial class DashboardPage : Page
    {
        #region Private Fields

        private ObservableCollection<PatientActivity> _recentActivities;

        private ObservableCollection<Appointment> _todayAppointments;
        private FirebaseSpecialistService _specialistService; 
        private FirebasePatientService _patientService;
        private SpecialistItem _currentSpecialist;
        private PatientActivity _selectedActivity;
        private ChatSessionData _currentChatSession;
        private DispatcherTimer _notificationRefreshTimer;
        private ObservableCollection<DocumentItem> _patientDocuments;
        private string _currentPatientIdForDocuments;
        private bool _documentsLoaded = false;


        #endregion

        #region Updated Fields for Patient-Centered Chat
        private PatientCenteredChatService _patientChatService;
        private ObservableCollection<PatientChatThread> _patientChatThreads;
        private PatientChatThread _currentChatThread;
        private DispatcherTimer _typingTimer;
        #endregion

        #region Constructor and Initialization

        public DashboardPage()
        {
            this.InitializeComponent();

            _specialistService = new FirebaseSpecialistService();
            _patientService = new FirebasePatientService();

            // Initialize collections
            _recentActivities = new ObservableCollection<PatientActivity>();
            _todayAppointments = new ObservableCollection<Appointment>();
            _patientChatThreads = new ObservableCollection<PatientChatThread>();

            // Initialize typing timer
            _typingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _typingTimer.Tick += (s, e) => { _typingTimer.Stop(); SendTypingIndicator(false); };

            // ✅ ADD THIS: Initialize notification refresh timer
            _notificationRefreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(15) // Check every 15 seconds
            };
            _notificationRefreshTimer.Tick += async (s, e) => await RefreshNotificationsAsync();
            _notificationRefreshTimer.Start();

            // Initialize tab controls and wire up events
            InitializeTabControls();

            // Initialize documents collection
            _patientDocuments = new ObservableCollection<DocumentItem>();
            // Subscribe to allocation events
            AllocationsPage.PatientAllocated += OnPatientAllocated;
        }

        /// <summary>
        /// ✅ NEW: Automatically refresh notifications to catch new allocations
        /// </summary>
        private async Task RefreshNotificationsAsync()
        {
            try
            {
                if (_currentSpecialist == null)
                    return;

                Debug.WriteLine("🔄 Auto-refreshing notifications...");

                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                    return;

                // Reload assigned patients (which includes pending notifications)
                await LoadAssignedPatientsAsync(authToken);

                Debug.WriteLine("✅ Notifications refreshed");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"⚠️ Error during notification refresh: {ex.Message}");
                // Don't show error to user for background refresh
            }
        }


        #region Initialize Patient Chat Service
        private async void InitializePatientChatService()
        {
            try
            {
                var currentUser = AuthManager.CurrentUser;
                if (currentUser == null || _currentSpecialist == null)
                    return;

                // Initialize patient-centered chat service
                _patientChatService = new PatientCenteredChatService(
                    currentUser.UserId,
                    _currentSpecialist.FullName,
                    "Specialist"
                );

                // Subscribe to chat events
                _patientChatService.OnMessageReceived += OnPatientChatMessageReceived;
                _patientChatService.OnChatThreadUpdated += OnPatientChatThreadUpdated;

                // Load existing chat threads
                await LoadPatientChatThreads();

                Debug.WriteLine("Patient chat service initialized successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error initializing patient chat service: {ex.Message}");
            }
        }

        private async Task LoadPatientChatThreads()
        {
            try
            {
                var threads = await _patientChatService.GetAllPatientChatThreads();

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    _patientChatThreads.Clear();
                    foreach (var thread in threads)
                    {
                        _patientChatThreads.Add(thread);
                    }
                });

                Debug.WriteLine($"Loaded {threads.Count} patient chat threads");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error loading patient chat threads: {ex.Message}");
            }
        }
        #endregion

        #region Updated Patient Chat Event Handlers
        private void OnPatientChatMessageReceived(object sender, PatientChatMessage message)
        {
            try
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    // If chat popup is open for this patient, add message to UI
                    if (ChatPopup.IsOpen && _currentChatThread?.PatientId == message.PatientId)
                    {
                        AddPatientMessageToUI(message);
                        ScrollChatToBottom();

                        // Show notification sound/visual indicator
                        ShowIncomingMessageIndicator(message);
                    }
                    else
                    {
                        // Show notification badge or toast
                        ShowPatientChatNotification(message);
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error handling received patient chat message: {ex.Message}");
            }
        }

        private void OnPatientChatThreadUpdated(object sender, PatientChatThread thread)
        {
            try
            {
                this.DispatcherQueue.TryEnqueue(async () =>
                {
                    await LoadPatientChatThreads();
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error handling chat thread update: {ex.Message}");
            }
        }
        #endregion

        #region Updated Start Patient Chat Method
        private async Task StartPatientChatSession(PatientActivity activity)
        {
            try
            {
                Debug.WriteLine($"Initiating patient discussion with coordinator about {activity.PatientName}");

                if (_patientChatService == null)
                {
                    InitializePatientChatService();
                    if (_patientChatService == null)
                    {
                        ShowErrorMessage("Chat service not available. Please try again.");
                        return;
                    }
                }

                // Create or get patient chat thread
                _currentChatThread = await _patientChatService.CreateOrGetPatientChatThread(
                    activity.PatientId,
                    activity.PatientName
                );

                if (_currentChatThread != null)
                {
                    // Join the chat for real-time updates
                    _patientChatService.JoinPatientChat(activity.PatientId);

                    // Load existing messages
                    var messages = await _patientChatService.GetPatientMessages(activity.PatientId);

                    // Show chat popup
                    await ShowPatientChatPopup(activity, messages);
                }
                else
                {
                    ShowErrorMessage("Failed to create patient chat thread.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error initiating patient chat session: {ex.Message}");
                ShowErrorMessage($"Failed to start patient discussion: {ex.Message}");
            }
        }

        private async Task ShowPatientChatPopup(PatientActivity activity, List<PatientChatMessage> existingMessages)
        {
            try
            {
                // Update chat header
                ChatPatientName.Text = $"Patient Discussion: {activity.PatientName}";
                ChatPatientInitials.Text = GetPatientInitials(activity.PatientName);
                TypingPatientInitials.Text = "C"; // Coordinator
                ChatStatus.Text = "Discussing with Coordinator";

                // Clear and load messages
                ChatMessagesPanel.Children.Clear();
                foreach (var message in existingMessages)
                {
                    AddPatientMessageToUI(message);
                }

                // Show popup and focus
                ChatPopup.IsOpen = true;
                MessageInput.Focus(FocusState.Keyboard);
                ScrollChatToBottom();

                Debug.WriteLine($"Patient chat popup opened for {activity.PatientName}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing patient chat popup: {ex.Message}");
                ShowErrorMessage($"Error opening patient chat: {ex.Message}");
            }
        }
        #endregion


        #region Updated Message Handling
        private async void SendCurrentMessage()
        {
            try
            {
                var messageText = MessageInput.Text.Trim();
                if (string.IsNullOrEmpty(messageText) || _currentChatThread == null)
                    return;

                // Send message through patient chat service
                bool success = await _patientChatService.SendPatientMessage(
                    _currentChatThread.PatientId,
                    _currentChatThread.PatientName,
                    messageText,
                    PatientMessageType.Discussion
                );

                if (success)
                {
                    // Create local message for immediate UI update
                    var localMessage = new PatientChatMessage
                    {
                        MessageId = Guid.NewGuid().ToString(),
                        SenderId = AuthManager.CurrentUser?.UserId ?? "current",
                        SenderName = _currentSpecialist?.FullName ?? "Doctor",
                        SenderRole = "Specialist",
                        Content = messageText,
                        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        PatientId = _currentChatThread.PatientId,
                        PatientName = _currentChatThread.PatientName,
                        IsFromCurrentUser = true,
                        IsFromSpecialist = true
                    };

                    AddPatientMessageToUI(localMessage);
                    MessageInput.Text = "";
                    SendButton.IsEnabled = false;
                    ScrollChatToBottom();

                    Debug.WriteLine($"Patient message sent: {messageText}");
                }
                else
                {
                    ShowErrorMessage("Failed to send message. Please try again.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error sending patient message: {ex.Message}");
                ShowErrorMessage($"Error sending message: {ex.Message}");
            }
        }

        private void AddPatientMessageToUI(PatientChatMessage message)
        {
            var messageGrid = new Grid();

            var messageBorder = new Border
            {
                CornerRadius = new CornerRadius(12, 12, message.IsFromCurrentUser ? 4 : 12, message.IsFromCurrentUser ? 12 : 4),
                Padding = new Thickness(12, 8, 12, 8),
                MaxWidth = 300,
                HorizontalAlignment = message.IsFromCurrentUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = message.IsFromCurrentUser
                    ? (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"]
                    : (message.IsFromSpecialist
                        ? new SolidColorBrush(Microsoft.UI.Colors.LightBlue)
                        : new SolidColorBrush(Microsoft.UI.Colors.LightGreen))
            };

            var messagePanel = new StackPanel();

            // Sender name (if not current user)
            if (!message.IsFromCurrentUser)
            {
                var senderText = new TextBlock
                {
                    Text = message.SenderRole == "Specialist" ? "Dr. " + message.SenderName : message.SenderName,
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Opacity = 0.8,
                    Margin = new Thickness(0, 0, 0, 2),
                    Foreground = message.IsFromSpecialist
                        ? new SolidColorBrush(Microsoft.UI.Colors.DarkBlue)
                        : new SolidColorBrush(Microsoft.UI.Colors.DarkGreen)
                };
                messagePanel.Children.Add(senderText);
            }

            var messageText = new TextBlock
            {
                Text = message.Content,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = message.IsFromCurrentUser
                    ? new SolidColorBrush(Microsoft.UI.Colors.White)
                    : new SolidColorBrush(Microsoft.UI.Colors.Black)
            };

            var timeText = new TextBlock
            {
                Text = message.TimeDisplay,
                FontSize = 10,
                Opacity = message.IsFromCurrentUser ? 0.8 : 0.6,
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = message.IsFromCurrentUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Foreground = message.IsFromCurrentUser
                    ? new SolidColorBrush(Microsoft.UI.Colors.White)
                    : new SolidColorBrush(Microsoft.UI.Colors.Black)
            };

            messagePanel.Children.Add(messageText);
            messagePanel.Children.Add(timeText);
            messageBorder.Child = messagePanel;
            messageGrid.Children.Add(messageBorder);

            ChatMessagesPanel.Children.Add(messageGrid);
        }

        private void ShowIncomingMessageIndicator(PatientChatMessage message)
        {
            // Flash chat header or show visual indicator
            // This could animate the chat header background briefly
        }

        private void ShowPatientChatNotification(PatientChatMessage message)
        {
            // Show toast notification or update notification badge
            ShowInfoMessage($"New message from {message.SenderName} about patient {message.PatientName}:\n{message.Content}");
        }
        #endregion

        #region Updated Typing Indicator
        private async void MessageInput_TextChanged(object sender, TextChangedEventArgs e)
        {
            SendButton.IsEnabled = !string.IsNullOrWhiteSpace(MessageInput.Text);

            // Send typing indicator
            if (_currentChatThread != null && !string.IsNullOrWhiteSpace(MessageInput.Text))
            {
                await SendTypingIndicator(true);
                _typingTimer.Stop();
                _typingTimer.Start();
            }
        }

        private async Task SendTypingIndicator(bool isTyping)
        {
            try
            {
                if (_patientChatService != null && _currentChatThread != null)
                {
                    await _patientChatService.SendTypingIndicator(_currentChatThread.PatientId, isTyping);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error sending typing indicator: {ex.Message}");
            }
        }
        #endregion

        #region Updated Chat Cleanup
        private void CloseChatPopup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentChatThread != null)
                {
                    _patientChatService?.LeavePatientChat(_currentChatThread.PatientId);
                }

                ChatPopup.IsOpen = false;
                _currentChatThread = null;
                MessageInput.Text = "";
                _typingTimer.Stop();

                Debug.WriteLine("Patient chat popup closed");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error closing chat popup: {ex.Message}");
            }
        }
        #endregion

        #region Updated Disposal
        private void DashboardPage_Unloaded(object sender, RoutedEventArgs e)
        {
            // Unsubscribe from allocation events
            AllocationsPage.PatientAllocated -= OnPatientAllocated;

            // Dispose services
            _specialistService?.Dispose();
            _patientService?.Dispose();
            _patientChatService?.Dispose();

            // Stop timers
            _typingTimer?.Stop();
            _notificationRefreshTimer?.Stop(); // ✅ ADD THIS

            // Unsubscribe from tab control events
            if (CurrentOverviewTabControl != null)
            {
                CurrentOverviewTabControl.ViewPatientDetailsRequested -= OnViewPatientDetailsRequested;
                CurrentOverviewTabControl.StartPatientChatRequested -= OnStartPatientChatRequested;
                CurrentOverviewTabControl.ViewAppointmentDetailsRequested -= OnViewAppointmentDetailsRequested;
                CurrentOverviewTabControl.CheckInAppointmentRequested -= OnCheckInAppointmentRequested;
                CurrentOverviewTabControl.ViewScheduleRequested -= OnViewScheduleRequested;
                CurrentOverviewTabControl.ViewAllActivitiesRequested -= OnViewAllActivitiesRequested;
                CurrentOverviewTabControl.ViewAllAlertsRequested -= OnViewAllAlertsRequested;
            }

            
        }
        #endregion

        private void InitializeTabControls()
        {
            try
            {
                // Wire up events for CurrentOverviewTab
                if (CurrentOverviewTabControl != null)
                {
                    CurrentOverviewTabControl.ViewPatientDetailsRequested += OnViewPatientDetailsRequested;
                    CurrentOverviewTabControl.StartPatientChatRequested += OnStartPatientChatRequested;
                    CurrentOverviewTabControl.ViewAppointmentDetailsRequested += OnViewAppointmentDetailsRequested;
                    CurrentOverviewTabControl.CheckInAppointmentRequested += OnCheckInAppointmentRequested;
                    CurrentOverviewTabControl.ViewScheduleRequested += OnViewScheduleRequested;
                    CurrentOverviewTabControl.ViewAllActivitiesRequested += OnViewAllActivitiesRequested;
                    CurrentOverviewTabControl.ViewAllAlertsRequested += OnViewAllAlertsRequested;

                    Debug.WriteLine("CurrentOverviewTab events wired up");
                }

                // Wire up events for BillingCarePlanTab
                
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error initializing tab controls: {ex.Message}");
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            await LoadDashboardDataFromDatabase();
        }

        #endregion

        #region Tab Control Event Handlers

        private async void OnViewPatientDetailsRequested(object sender, PatientActivity activity)
        {
            try
            {
                Debug.WriteLine($"View Patient Details requested for: {activity.PatientName}");
                await NavigateToPatientDetailsPageAsync(activity);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error handling view patient details request: {ex.Message}");
                ShowErrorMessage($"Error loading patient details: {ex.Message}");
            }
        }

        private async void OnStartPatientChatRequested(object sender, PatientActivity activity)
        {
            try
            {
                Debug.WriteLine($"Start Patient Chat requested for: {activity.PatientName}");
                await StartPatientChatSession(activity);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error starting patient chat: {ex.Message}");
                ShowErrorMessage($"Error starting chat: {ex.Message}");
            }
        }

        private void OnViewAppointmentDetailsRequested(object sender, Appointment appointment)
        {
            try
            {
                Debug.WriteLine($"View Appointment Details requested for: {appointment.PatientName}");

                if (!string.IsNullOrEmpty(appointment.PatientId))
                {
                    HideDashboardContent();
                    ContentFrame.Navigate(typeof(PatientDetailsPage), appointment.PatientId);
                }
                else
                {
                    HideDashboardContent();
                    ContentFrame.Navigate(typeof(PatientsPage));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error viewing appointment details: {ex.Message}");
            }
        }

        private void OnCheckInAppointmentRequested(object sender, Appointment appointment)
        {
            try
            {
                Debug.WriteLine($"Check In Appointment requested for: {appointment.PatientName}");
                ShowInfoMessage($"Patient {appointment.PatientName} has been checked in for their {appointment.AppointmentType}.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking in appointment: {ex.Message}");
            }
        }

        private void OnViewScheduleRequested(object sender, EventArgs e)
        {
            try
            {
                Debug.WriteLine("View Schedule requested");
                HideDashboardContent();
                ContentFrame.Navigate(typeof(AppointmentsPage));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error viewing schedule: {ex.Message}");
            }
        }

        private void OnViewAllActivitiesRequested(object sender, EventArgs e)
        {
            try
            {
                Debug.WriteLine("View All Activities requested");
                HideDashboardContent();
                ContentFrame.Navigate(typeof(PatientsPage));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error viewing all activities: {ex.Message}");
            }
        }

        private void OnViewAllAlertsRequested(object sender, EventArgs e)
        {
            try
            {
                Debug.WriteLine("View All Alerts requested");
                ShowInfoMessage("Alerts page would open here in a full implementation.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error viewing all alerts: {ex.Message}");
            }
        }

        private void OnReviewCarePlanRequested(object sender, Controls.CarePlanItem carePlan)
        {
            try
            {
                Debug.WriteLine($"Review Care Plan requested for: {carePlan.PatientName}");
                ShowInfoMessage($"Care plan review for {carePlan.PatientName} would open here.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error reviewing care plan: {ex.Message}");
            }
        }

        #endregion

        #region Data Loading and Management

        /// <summary>
        /// Load dashboard data from database and update tab controls
        /// </summary>
        private async Task LoadDashboardDataFromDatabase()
        {
            try
            {
                Debug.WriteLine("Loading dashboard data from database...");

                if (!AuthManager.IsAuthenticated)
                {
                    Debug.WriteLine("No authenticated user found");
                    LoadDemoData();
                    return;
                }

                var currentUser = AuthManager.CurrentUser;
                if (currentUser?.Role != UserRole.Specialist)
                {
                    Debug.WriteLine($"User is not a doctor. Role: {currentUser?.Role}");
                    LoadDemoData();
                    return;
                }

                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("No auth token available");
                    LoadDemoData();
                    return;
                }

                ShowLoadingState();

                // Find current doctor
                _currentSpecialist = await FindCurrentSpecialistByUserIdAsync(authToken, currentUser.UserId);
                if (_currentSpecialist == null)
                {
                    Debug.WriteLine($"Current doctor not found for user ID: {currentUser.UserId}");
                    ShowErrorMessage($"Doctor profile not found. Please contact system administrator.");
                    LoadDemoData();
                    InitializePatientChatService();
                    return;
                }

                Debug.WriteLine($"Found current doctor: Dr. {_currentSpecialist.FullName}");

                // Update welcome message
                await UpdateWelcomeMessage();

                // Load assigned patients
                await LoadAssignedPatientsAsync(authToken);

                // Update dashboard statistics and tab controls
                await UpdateDashboardDataAndTabs(authToken);

                // **ADD THIS: Load real care plans for Billing tab**
                if (BillingCarePlanTabControl != null)
                {
                    await BillingCarePlanTabControl.LoadRealCarePlansAsync(currentUser.Email);
                }

                HideLoadingState();
                Debug.WriteLine("Dashboard data loaded successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error loading dashboard data: {ex.Message}");
                ShowErrorMessage($"Failed to load dashboard data: {ex.Message}");
                LoadDemoData();
                HideLoadingState();
            }
        }

        /// <summary>
        /// Update dashboard statistics and refresh tab controls
        /// </summary>
        private async Task UpdateDashboardDataAndTabs(string authToken)
        {
            try
            {
                // Calculate statistics
                var stats = await CalculateDashboardStatistics(authToken);

                // Update Current Overview tab
                if (CurrentOverviewTabControl != null)
                {
                    CurrentOverviewTabControl.UpdateStatistics(
                        stats.TotalPatients,
                        stats.RecordsAccessedToday,
                        stats.PendingAlerts
                    );

                    CurrentOverviewTabControl.LoadActivities(_recentActivities);
                    CurrentOverviewTabControl.LoadAppointments(_todayAppointments);
                }

                // Update Billing & Care Plan tab
                if (BillingCarePlanTabControl != null)
                {
                    

                    // Load care plans and billing activities
                    await LoadBillingAndCarePlanData();
                }

                Debug.WriteLine("Dashboard tabs updated successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating dashboard tabs: {ex.Message}");
            }
        }

        /// <summary>
        /// Calculate dashboard statistics
        /// </summary>
        private async Task<DashboardStatistics> CalculateDashboardStatistics(string authToken)
        {
            try
            {
                var workload = await _specialistService.GetSpecialistWorkloadAsync(_currentSpecialist.SpecialistId);

                int totalPatients = workload?.CurrentPatientCount ?? _currentSpecialist.CurrentPatientCount ?? 0;
                int recordsAccessed = _recentActivities.Count;
                int pendingAlerts = CalculatePendingAlerts();

                return new DashboardStatistics
                {
                    TotalPatients = totalPatients,
                    RecordsAccessedToday = recordsAccessed,
                    PendingAlerts = pendingAlerts,
                    OutstandingBills = "$12,450",
                    MonthlyRevenue = "$45,230",
                    InsuranceClaims = "12"
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error calculating statistics: {ex.Message}");
                return new DashboardStatistics
                {
                    TotalPatients = 0,
                    RecordsAccessedToday = 0,
                    PendingAlerts = 0,
                    OutstandingBills = "$0",
                    MonthlyRevenue = "$0",
                    InsuranceClaims = "0"
                };
            }
        }

        /// <summary>
        /// Load billing and care plan data for the billing tab
        /// </summary>
        private async Task LoadBillingAndCarePlanData()
        {
            try
            {
               
                Debug.WriteLine("Billing and care plan data loaded");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error loading billing data: {ex.Message}");
            }
        }

       
        /// ✅ FIXED: Load patients assigned to current specialist
        /// Separates pending notifications from accepted patients
        /// </summary>
        private async Task LoadAssignedPatientsAsync(string authToken)
        {
            try
            {
                if (_currentSpecialist == null || string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("❌ Cannot load patients: Specialist or auth token missing");
                    return;
                }

                Debug.WriteLine($"🔄 Loading patients for specialist: {_currentSpecialist.FullName}");

                // Get all patients
                var allPatients = await _patientService.GetAllPatientsAsync(authToken);

                if (allPatients == null || !allPatients.Any())
                {
                    Debug.WriteLine("⚠️ No patients found");
                    return;
                }

                // ✅ CRITICAL FIX: Filter patients into TWO categories

                // 1. PENDING NOTIFICATIONS - Patients awaiting acceptance
                var pendingPatients = allPatients.Where(p =>
                    !p.IsDraft &&
                    p.AssignedDoctorId == _currentSpecialist.UserId &&  // ✅ Assigned to THIS specialist
                    p.Status == "Awaiting Specialist Acceptance" &&
                    p.IsAccepted == false &&  // ✅ KEY: Must be explicitly NOT accepted
                    (p.FromOrigin == "AllocationsModule" || p.fromOrigin == "AllocationsModule")  // ✅ Came from allocations
                ).ToList();

                // 2. ACTIVE PATIENTS - Already accepted patients
                var acceptedPatients = allPatients.Where(p =>
                    !p.IsDraft &&
                    p.AssignedDoctorId == _currentSpecialist.UserId &&  // ✅ Assigned to THIS specialist
                    p.Status == "Assigned" &&
                    p.IsAccepted == true  // ✅ KEY: Must be explicitly accepted
                ).ToList();

                Debug.WriteLine($"✅ Found {pendingPatients.Count} pending patients (notifications)");
                Debug.WriteLine($"✅ Found {acceptedPatients.Count} accepted patients (active)");

                // Update UI on main thread
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    // ✅ Clear existing activities
                    _recentActivities.Clear();

                    //// ✅ Add PENDING patients first (these appear as notifications)
                    //foreach (var patient in pendingPatients.OrderByDescending(p => p.AllocatedDate))
                    //{
                    //    var activity = new PatientActivity
                    //    {
                    //        PatientId = patient.PatientId,
                    //        PatientName = patient.PatientName,
                    //        ActivityType = "Pending Acceptance",
                    //        Description = $"New patient allocated - requires your acceptance",
                    //        Timestamp = (DateTime?)(patient.AllocatedDate ?? patient.LastUpdate ?? DateTime.Now),
                    //        Status = patient.Status,
                    //        IsAccepted = false,  // ✅ NOT accepted yet
                    //        IsPending = true,    // ✅ Mark as pending notification
                    //        FromOrigin = patient.FromOrigin ?? patient.fromOrigin,
                    //        ReferralType = patient.ReferralType ?? "General Consultation"
                    //    };

                    //    _recentActivities.Add(activity);
                    //    Debug.WriteLine($"   📌 PENDING: {patient.PatientName} - {patient.Status}");
                    //}

                    // ✅ Add ACCEPTED patients (regular activities)
                    foreach (var patient in acceptedPatients.OrderByDescending(p => p.LastUpdated))
                    {
                        var activity = new PatientActivity
                        {
                            PatientId = patient.UserId,
                            PatientName =  patient.FullName,
                            ActivityType = "Assigned",
                            ActivityDescription = $"Active patient - {patient.ReferralType ?? "General Consultation"}",  // ✅ ADD THIS
                            ActivityTime = GetTimeAgoString(patient.AcceptedDate ?? DateTime.Now),  // ✅ ADD THIS
                            Timestamp = patient.AcceptedDate ?? DateTime.Now,
                            Status = patient.Status,
                            IsAccepted = true,
                            IsPending = false,
                            IsChatAvailable = true,  // ✅ ADD THIS so chat button shows
                            ReferralType = patient.ReferralType ?? "General Consultation"
                        };

                        _recentActivities.Add(activity);
                        Debug.WriteLine($"   ✅ ACCEPTED: {patient.PatientName} - {patient.Status}");
                    }

                    // ✅ Update notification badge count
                    UpdateNotificationBadge(pendingPatients.Count);

                    Debug.WriteLine($"🎯 Dashboard updated: {pendingPatients.Count} notifications, {acceptedPatients.Count} active patients");
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error loading assigned patients: {ex.Message}");
                Debug.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Helper method to format time ago string
        /// </summary>
        private string GetTimeAgoString(DateTime dateTime)
        {
            var timeSpan = DateTime.Now - dateTime;

            if (timeSpan.TotalMinutes < 1)
                return "Just now";
            if (timeSpan.TotalMinutes < 60)
                return $"{(int)timeSpan.TotalMinutes} mins ago";
            if (timeSpan.TotalHours < 24)
                return $"{(int)timeSpan.TotalHours} hours ago";
            if (timeSpan.TotalDays < 7)
                return $"{(int)timeSpan.TotalDays} days ago";

            return dateTime.ToString("MMM dd, yyyy");
        }
        /// <summary>
        /// ✅ NEW: Update notification badge with pending count
        /// </summary>
        private void UpdateNotificationBadge(int pendingCount)
        {
            try
            {
                // Update badge visibility and count
                if (NotificationBadge != null)
                {
                    NotificationBadge.Visibility = pendingCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                    NotificationBadge.Equals( pendingCount);
                   
                }

                // Update text badge if you have one
                if (NotificationCount != null)
                {
                    NotificationCount.Text = pendingCount.ToString();
                    NotificationCount.Visibility = pendingCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                }

                Debug.WriteLine($"🔔 Notification badge updated: {pendingCount} pending");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"⚠️ Error updating notification badge: {ex.Message}");
            }
        }

        /// <summary>
        /// Process assigned patients for dashboard display
        /// </summary>
        private async Task ProcessAssignedPatientsForDashboard(List<PatientRecordItem> assignedPatients)
        {
            try
            {
                var sortedPatients = assignedPatients
                    .OrderByDescending(p => p.LastActivity == "Patient assigned to specialist" ? 1 : 0)
                    .ThenByDescending(p => p.LastUpdated)
                    .ToList();

                // Create recent activities
                foreach (var patient in sortedPatients.Take(10))
                {
                    var activity = CreatePatientActivity(patient);
                    _recentActivities.Add(activity);
                }

                // Create today's appointments
                var today = DateTime.Today;
                var patientsWithAppointments = assignedPatients
                    .Where(p => HasUpcomingAppointment(p, today))
                    .OrderBy(p => GetAppointmentDateTime(p.AppointmentDate))
                    .ToList();

                foreach (var patient in patientsWithAppointments.Take(8))
                {
                    var appointment = CreateAppointmentFromPatient(patient);
                    if (appointment != null)
                    {
                        _todayAppointments.Add(appointment);
                    }
                }

                Debug.WriteLine($"Created {_recentActivities.Count} activities and {_todayAppointments.Count} appointments");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error processing assigned patients: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Load patient documents when showing the PatientDetailsDialog - FIXED VERSION
        /// </summary>
        /// 
        private async void PatientInfoTabView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                var tabView = sender as TabView;
                if (tabView == null)
                {
                    Debug.WriteLine("⚠️ TabView is null in PatientInfoTabView_SelectionChanged");
                    return;
                }

                Debug.WriteLine($"📑 Tab changed. Selected index: {tabView.SelectedIndex}");

                // Check if Documents tab is selected (adjust index based on your tab order)
                // Based on your XAML:
                // Tab 0 = Personal Info
                // Tab 1 = Medical History  
                // Tab 2 = Referral Details
                // Tab 3 = Documents

                if (tabView.SelectedIndex == 3 && !_documentsLoaded)
                {
                    Debug.WriteLine("📄 Documents tab selected - loading documents...");

                    // Only load if we have a patient ID and haven't loaded yet
                    if (!string.IsNullOrEmpty(_currentPatientIdForDocuments))
                    {
                        await LoadPatientDocuments(_currentPatientIdForDocuments);
                        _documentsLoaded = true;
                        Debug.WriteLine("✅ Documents loaded successfully");
                    }
                    else
                    {
                        Debug.WriteLine("⚠️ No patient ID available for document loading");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error in PatientInfoTabView_SelectionChanged: {ex.Message}");
                Debug.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        private async Task LoadPatientDocuments(string patientId)
        {
            try
            {
                Debug.WriteLine($"📄 [DIALOG] Loading documents for patient: {patientId}");

                _currentPatientIdForDocuments = patientId;

                // ✅ CRITICAL: Check if collection is initialized
                if (_patientDocuments == null)
                {
                    Debug.WriteLine("⚠️ _patientDocuments is NULL - initializing now");
                    _patientDocuments = new ObservableCollection<DocumentItem>();
                }

                // ✅ CRITICAL: Check if UI elements exist (they might not be loaded yet)
                bool hasDocumentUI = DocumentsLoadingRing != null &&
                                     PatientDocumentsListView != null &&
                                     NoDocumentsMessage != null;

                if (!hasDocumentUI)
                {
                    Debug.WriteLine("⚠️ [DIALOG] Document UI elements not ready - retrying in 500ms");

                    // Wait for UI to be fully loaded
                    await Task.Delay(500);

                    // Check again
                    hasDocumentUI = DocumentsLoadingRing != null &&
                                   PatientDocumentsListView != null &&
                                   NoDocumentsMessage != null;

                    if (!hasDocumentUI)
                    {
                        Debug.WriteLine("❌ [DIALOG] Document UI elements still not available - aborting");
                        return;
                    }
                }

                Debug.WriteLine("✅ [DIALOG] All UI elements verified - proceeding with document load");

                // Show loading state
                await this.DispatcherQueue.EnqueueAsync(() =>
                {
                    try
                    {
                        if (DocumentsLoadingRing != null)
                        {
                            DocumentsLoadingRing.IsActive = true;
                            DocumentsLoadingRing.Visibility = Visibility.Visible;
                            Debug.WriteLine("✅ Loading ring activated");
                        }
                        if (PatientDocumentsListView != null)
                        {
                            PatientDocumentsListView.Visibility = Visibility.Collapsed;
                        }
                        if (NoDocumentsMessage != null)
                        {
                            NoDocumentsMessage.Visibility = Visibility.Collapsed;
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"⚠️ Error setting loading state: {ex.Message}");
                    }
                });

                // Get auth token
                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("❌ [DIALOG] No auth token available");
                    await ShowNoDocumentsStateAsync();
                    return;
                }

                // ✅ Load documents from Firebase
                Debug.WriteLine($"🔄 [DIALOG] Calling ListPatientDocumentsFromStorageAsync...");
                var documents = await _patientService.ListPatientDocumentsFromStorageAsync(patientId, authToken);
                Debug.WriteLine($"✅ [DIALOG] Received {documents?.Count ?? 0} documents from Firebase");

                // Update UI
                await this.DispatcherQueue.EnqueueAsync(() =>
                {
                    try
                    {
                        // Clear existing documents
                        if (_patientDocuments != null)
                        {
                            _patientDocuments.Clear();
                            Debug.WriteLine("✅ Cleared existing documents collection");
                        }

                        if (documents != null && documents.Any())
                        {
                            Debug.WriteLine($"📄 [DIALOG] Adding {documents.Count} documents to collection");

                            // Add documents to collection
                            foreach (var doc in documents)
                            {
                                _patientDocuments?.Add(doc);
                                Debug.WriteLine($"   ✅ Added: {doc.Name ?? doc.FileName ?? "Unnamed"}");
                            }

                            // Show the list
                            if (PatientDocumentsListView != null)
                            {
                                PatientDocumentsListView.ItemsSource = _patientDocuments;
                                PatientDocumentsListView.Visibility = Visibility.Visible;
                                Debug.WriteLine("✅ ListView made visible with documents");
                            }

                            if (NoDocumentsMessage != null)
                            {
                                NoDocumentsMessage.Visibility = Visibility.Collapsed;
                            }

                            if (DocumentCountText != null)
                            {
                                DocumentCountText.Text = $"{documents.Count} document{(documents.Count != 1 ? "s" : "")} available";
                                Debug.WriteLine($"✅ Document count updated: {DocumentCountText.Text}");
                            }
                        }
                        else
                        {
                            Debug.WriteLine("ℹ️ [DIALOG] No documents found - showing empty state");
                            ShowNoDocumentsStateSync();
                        }

                        // Hide loading indicator
                        if (DocumentsLoadingRing != null)
                        {
                            DocumentsLoadingRing.IsActive = false;
                            DocumentsLoadingRing.Visibility = Visibility.Collapsed;
                            Debug.WriteLine("✅ Loading ring hidden");
                        }

                        Debug.WriteLine("✅ [DIALOG] Document loading complete!");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"❌ Error updating UI with documents: {ex.Message}");
                        Debug.WriteLine($"Stack trace: {ex.StackTrace}");
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ [DIALOG] Error loading patient documents: {ex.Message}");
                Debug.WriteLine($"Stack trace: {ex.StackTrace}");

                await this.DispatcherQueue.EnqueueAsync(() =>
                {
                    ShowNoDocumentsStateSync();
                });
            }
        }

        // ✅ Async version of ShowNoDocumentsState
        private async Task ShowNoDocumentsStateAsync()
        {
            await this.DispatcherQueue.EnqueueAsync(() =>
            {
                ShowNoDocumentsStateSync();
            });
        }

        // ✅ Synchronous version (to be called from within DispatcherQueue)
        private void ShowNoDocumentsStateSync()
        {
            try
            {
                if (DocumentsLoadingRing != null)
                {
                    DocumentsLoadingRing.IsActive = false;
                    DocumentsLoadingRing.Visibility = Visibility.Collapsed;
                }
                if (PatientDocumentsListView != null)
                {
                    PatientDocumentsListView.Visibility = Visibility.Collapsed;
                }
                if (NoDocumentsMessage != null)
                {
                    NoDocumentsMessage.Visibility = Visibility.Visible;
                }
                if (DocumentCountText != null)
                {
                    DocumentCountText.Text = "0 documents available";
                }
                Debug.WriteLine("✅ No documents state displayed");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"⚠️ Error in ShowNoDocumentsStateSync: {ex.Message}");
            }
        }

        // ✅ Keep your existing ShowNoDocumentsState for compatibility
        private void ShowNoDocumentsState()
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                ShowNoDocumentsStateSync();
            });
        }
        private async void RefreshDocuments_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_currentPatientIdForDocuments))
                {
                    Debug.WriteLine("⚠️ No patient ID set for document refresh");
                    return;
                }

                Debug.WriteLine("🔄 Refreshing documents...");
                await LoadPatientDocuments(_currentPatientIdForDocuments);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error refreshing documents: {ex.Message}");
                ShowErrorMessage("Failed to refresh documents. Please try again.");
            }
        }

        private async void ViewDocument_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var button = sender as Button;
                var document = button?.Tag as DocumentItem;

                if (document == null)
                {
                    Debug.WriteLine("⚠️ No document found in button tag");
                    return;
                }

                Debug.WriteLine($"👁️ Viewing document: {document.Name}");

                if (string.IsNullOrEmpty(document.Url))
                {
                    ShowErrorMessage("Document URL is not available.");
                    return;
                }

                // Open the document URL in the default browser
                var uri = new Uri(document.Url);
                await Windows.System.Launcher.LaunchUriAsync(uri);

                Debug.WriteLine($"✅ Launched document viewer for: {document.Name}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error viewing document: {ex.Message}");
                ShowErrorMessage($"Failed to open document: {ex.Message}");
            }
        }


        /// <summary>
        /// Document item click (alternative to buttons)
        /// </summary>
        private async void DocumentItem_Click(object sender, ItemClickEventArgs e)
        {
            try
            {
                var document = e.ClickedItem as DocumentItem;
                if (document != null)
                {
                    Debug.WriteLine($"📄 Document clicked: {document.Name}");

                    // Open document in browser
                    if (!string.IsNullOrEmpty(document.Url))
                    {
                        var uri = new Uri(document.Url);
                        await Windows.System.Launcher.LaunchUriAsync(uri);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error opening document: {ex.Message}");
                ShowErrorMessage($"Failed to open document: {ex.Message}");
            }
        }

        #endregion

        #region Helper Methods

        private async Task<SpecialistItem> FindCurrentSpecialistByUserIdAsync(string authToken, string userId)
        {
            try
            {
                var allSpecialists = await _specialistService.GetAllSpecialistsAsync();
                return allSpecialists?.FirstOrDefault(d =>
                    !string.IsNullOrEmpty(d.UserId) &&
                    d.UserId.Equals(userId, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error finding current specialist: {ex.Message}");
                return null;
            }
        }

        private bool IsPatientAssignedToDoctor(PatientRecordItem patient, SpecialistItem doctor)
        {
            if (patient == null || doctor == null) return false;

            if (!string.IsNullOrEmpty(patient.PrimaryPhysician))
            {
                var primaryPhysician = patient.PrimaryPhysician.ToLower();
                return primaryPhysician.Contains(doctor.FullName.ToLower()) ||
                       primaryPhysician.Contains(doctor.SpecialistId.ToLower()) ||
                       (!string.IsNullOrEmpty(doctor.UserId) && primaryPhysician.Contains(doctor.UserId.ToLower()));
            }

            if (!string.IsNullOrEmpty(patient.AssignedDoctorId) &&
                !string.IsNullOrEmpty(doctor.UserId) &&
                patient.AssignedDoctorId.Equals(doctor.UserId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private bool IsFromAllocationsModule(PatientRecordItem patient)
        {
            // Check both possible field name variations
            var origin = patient.fromOrigin ?? patient.FromOrigin;

            return !string.IsNullOrEmpty(origin) &&
                   origin.Equals("AllocationsModule", StringComparison.OrdinalIgnoreCase);
        }

        private bool HasUpcomingAppointment(PatientRecordItem patient, DateTime today)
        {
            if (string.IsNullOrEmpty(patient.AppointmentDate)) return false;

            var appointmentDate = GetAppointmentDateTime(patient.AppointmentDate);
            if (!appointmentDate.HasValue) return false;

            return appointmentDate.Value.Date >= today &&
                   appointmentDate.Value.Date <= today.AddDays(7);
        }

        private DateTime? GetAppointmentDateTime(string appointmentDateString)
        {
            if (string.IsNullOrEmpty(appointmentDateString)) return null;
            return DateTime.TryParse(appointmentDateString, out DateTime appointmentDateTime)
                ? appointmentDateTime
                : null;
        }

        private PatientActivity CreatePatientActivity(PatientRecordItem patient)
        {
            var timeSinceUpdate = DateTime.Now - patient.LastUpdated;
            string timeText = FormatTimeAgo(timeSinceUpdate);
            string activityDescription = DetermineActivityDescription(patient);

            bool isRecentlyAssigned = !string.IsNullOrEmpty(patient.PrimaryPhysician) &&
                                      timeSinceUpdate.TotalHours < 1 &&
                                      patient.LastActivity == "Patient assigned to specialist";

            if (isRecentlyAssigned)
            {
                activityDescription = "Recently assigned to your care via allocation system";
                timeText = "Just assigned";
            }

            bool isAccepted = IsPatientAssignedToDoctor(patient, _currentSpecialist);

            return new PatientActivity
            {
                PatientName = $"{patient.FirstName} {patient.LastName}".Trim(),
                ActivityDescription = activityDescription,
                ActivityTime = timeText,
                ProfileImage = "/Assets/default-patient.png",
                PatientId = patient.PatientId,
                IsAccepted = isAccepted,
                Status = isAccepted ? "Assigned" : "Pending",
                ReferralType = DetermineReferralType(patient),
                AssignedDate = isAccepted ? patient.LastUpdated.ToString("MMM dd") : "Not assigned"
            };
        }

        private Appointment CreateAppointmentFromPatient(PatientRecordItem patient)
        {
            try
            {
                if (string.IsNullOrEmpty(patient.AppointmentDate)) return null;

                var appointmentDateTime = GetAppointmentDateTime(patient.AppointmentDate);

                if (appointmentDateTime.HasValue)
                {
                    return new Appointment
                    {
                        PatientName = $"{patient.FirstName} {patient.LastName}".Trim(),
                        Time = appointmentDateTime.Value.ToString("h:mm tt"),
                        AppointmentType = DetermineAppointmentType(patient),
                        PatientImage = "/Assets/default-patient.png",
                        PatientId = patient.PatientId,
                        AppointmentDateTime = appointmentDateTime.Value
                    };
                }

                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating appointment for patient {patient.PatientId}: {ex.Message}");
                return null;
            }
        }

        private string DetermineActivityDescription(PatientRecordItem patient)
        {
            var hoursSinceUpdate = (DateTime.Now - patient.LastUpdated).TotalHours;

            if (!string.IsNullOrEmpty(patient.LastActivity) &&
                patient.LastActivity.Contains("assigned") &&
                hoursSinceUpdate < 2)
            {
                return "Recently assigned through allocation system - schedule consultation";
            }

            if (!string.IsNullOrEmpty(patient.PrimaryPhysician) && hoursSinceUpdate < 2)
            {
                return "Recently assigned to your care";
            }

            if (!string.IsNullOrEmpty(patient.AppointmentDate))
            {
                var appointmentDate = GetAppointmentDateTime(patient.AppointmentDate);
                if (appointmentDate.HasValue)
                {
                    var hoursUntilAppointment = (appointmentDate.Value - DateTime.Now).TotalHours;
                    if (hoursUntilAppointment < 24 && hoursUntilAppointment > 0)
                        return "Appointment scheduled for today";
                    else if (hoursUntilAppointment < 168 && hoursUntilAppointment > 0)
                        return "Appointment scheduled this week";
                }
            }

            if (hoursSinceUpdate > 72)
            {
                return "May need follow-up - no recent activity";
            }

            return "Patient record updated";
        }

        private string DetermineAppointmentType(PatientRecordItem patient)
        {
            var complaints = $"{patient.PrimaryComplaint} {patient.ChiefComplaint}".ToLower();

            if (complaints.Contains("follow") || complaints.Contains("check"))
                return "Follow-up Consultation";
            if (complaints.Contains("new") || string.IsNullOrEmpty(patient.PrimaryComplaint?.Trim()))
                return "New Patient Consultation";
            if (complaints.Contains("medication"))
                return "Medication Review";
            if (complaints.Contains("urgent") || complaints.Contains("emergency"))
                return "Urgent Consultation";

            return "General Consultation";
        }

        private string DetermineReferralType(PatientRecordItem patient)
        {
            if (!string.IsNullOrEmpty(patient.ReferralReason))
                return patient.ReferralReason;
            return "General Consultation";
        }

        private string FormatTimeAgo(TimeSpan timeSpan)
        {
            if (timeSpan.TotalMinutes < 1)
                return "Just now";
            else if (timeSpan.TotalMinutes < 60)
                return $"{(int)timeSpan.TotalMinutes} min{((int)timeSpan.TotalMinutes == 1 ? "" : "s")} ago";
            else if (timeSpan.TotalHours < 24)
                return $"{(int)timeSpan.TotalHours} hr{((int)timeSpan.TotalHours == 1 ? "" : "s")} ago";
            else if (timeSpan.TotalDays < 7)
                return $"{(int)timeSpan.TotalDays} day{((int)timeSpan.TotalDays == 1 ? "" : "s")} ago";
            else
                return $"{(int)(timeSpan.TotalDays / 7)} week{((int)(timeSpan.TotalDays / 7) == 1 ? "" : "s")} ago";
        }

        private int CalculatePendingAlerts()
        {
            int alerts = 0;
            var now = DateTime.Now;

            // Count appointments in next hour that need attention
            foreach (var appointment in _todayAppointments)
            {
                if (appointment.AppointmentDateTime.HasValue)
                {
                    var timeUntilAppointment = appointment.AppointmentDateTime.Value - now;
                    if (timeUntilAppointment.TotalHours < 1 && timeUntilAppointment.TotalMinutes > 0)
                    {
                        alerts++;
                    }
                }
            }

            // Count overdue activities
            foreach (var activity in _recentActivities)
            {
                if (activity.Description.Contains("schedule appointment") ||
                    activity.Description.Contains("need follow-up"))
                {
                    alerts++;
                }
            }

            return Math.Max(alerts, 0);
        }

        private async Task UpdateWelcomeMessage()
        {
            try
            {
                if (_currentSpecialist != null)
                {
                    this.DispatcherQueue.TryEnqueue(() =>
                    {
                        var welcomeText = $"Welcome back, Dr. {_currentSpecialist.LastName}";
                        var currentDateText = DateTime.Now.ToString("dddd, MMMM dd, yyyy");

                        WelcomeTextBlock.Text = welcomeText;
                        CurrentDateTextBlock.Text = currentDateText;
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating welcome message: {ex.Message}");
            }
        }

        private void ShowLoadingState()
        {
            // Loading states handled by individual tab controls
        }

        private void HideLoadingState()
        {
            // Loading states handled by individual tab controls
        }

        private void LoadDemoData()
        {
            Debug.WriteLine("Loading demo data as fallback...");

            _recentActivities.Clear();
            _todayAppointments.Clear();

            _recentActivities.Add(new PatientActivity
            {
                PatientName = "Demo Patient",
                ActivityDescription = "No real data available - using demo mode",
                ActivityTime = "Demo",
                ProfileImage = "/Assets/default-patient.png"
            });

            _todayAppointments.Add(new Appointment
            {
                PatientName = "Demo Appointment",
                Time = "Demo Time",
                AppointmentType = "Demo Consultation",
                PatientImage = "/Assets/default-patient.png"
            });

            // Update tab controls with demo data
            if (CurrentOverviewTabControl != null)
            {
                CurrentOverviewTabControl.UpdateStatistics(0, 0, 0);
                CurrentOverviewTabControl.LoadActivities(_recentActivities);
                CurrentOverviewTabControl.LoadAppointments(_todayAppointments);
            }

           
        }

        #endregion

        #region Navigation and UI Event Handlers

        private async void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            NavigationViewItem selectedItem = args.SelectedItem as NavigationViewItem;
            if (selectedItem != null)
            {
                string pageName = selectedItem.Tag.ToString();
                switch (pageName)
                {
                    case "dashboard":
                        ShowDashboardContent();
                        break;
                    case "patients":
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(SpecialistPatientPage));
                        break;
                    case "appointments":
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(AppointmentsPage));
                        break;
                    case "messages":
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(MessagesPage));
                        break;
                    case "Preliminary":
                        await ShowNoPatientSelectedDialog();
                        break;
                    case "ICD10Page":
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(ICD10CodesPage));
                        break;
                   
                    case "help":
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(HelpPage));
                        break;
                    default:
                        ShowDashboardContent();
                        break;
                }
            }
        }

        private async Task ShowNoPatientSelectedDialog()
        {
            var dialog = new ContentDialog
            {
                Title = "Patient Required",
                Content = "Please select a patient from the Patient Intake page before creating an assessment.\n\n" +
                         "To create an assessment:\n" +
                         "1. Go to 'Patient Intake'\n" +
                         "2. Select a patient\n" +
                         "3. Click 'Add Assessment' button",
                CloseButtonText = "OK",
                PrimaryButtonText = "Go to Patient Intake",
                XamlRoot = this.XamlRoot
            };

            var result = await dialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                HideDashboardContent();
                ContentFrame.Navigate(typeof(SpecialistPatientPage));
            }
        }


        private void ShowDashboardContent()
        {
            if (DashboardContent != null)
                DashboardContent.Visibility = Visibility.Visible;
            if (ContentFrame != null)
                ContentFrame.Visibility = Visibility.Collapsed;
        }

        private void HideDashboardContent()
        {
            if (DashboardContent != null)
                DashboardContent.Visibility = Visibility.Collapsed;
            if (ContentFrame != null)
                ContentFrame.Visibility = Visibility.Visible;
        }

        private void DashboardTabView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (DashboardTabView.SelectedItem is TabViewItem selectedTab)
                {
                    Debug.WriteLine($"Dashboard tab changed to: {selectedTab.Header}");

                    switch (selectedTab.Name)
                    {
                        case "CurrentTab":
                            // Current overview is already loaded
                            break;
                        case "BillingTab":
                            // 🔧 LOAD DATA WHEN TAB IS SELECTED
                            var currentUser = AuthManager.CurrentUser;
                            if (BillingCarePlanTabControl != null && currentUser != null)
                            {
                                Debug.WriteLine("Loading care plans for billing tab...");
                                 BillingCarePlanTabControl.LoadRealCarePlansAsync(currentUser.Email);
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error changing dashboard tab: {ex.Message}");
            }
        }

        private void NavView_PaneOpening(NavigationView sender, object args)
        {
            Debug.WriteLine("Navigation pane opening");
        }

        private void NavView_PaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args)
        {
            Debug.WriteLine("Navigation pane closing");
        }

        #endregion

        #region Patient Details Navigation and Chat

        /// <summary>
        /// Navigate to patient details page
        /// </summary>
        private async Task NavigateToPatientDetailsPageAsync(PatientActivity activity)
        {
            try
            {
                Debug.WriteLine($"Loading patient details for: {activity.PatientName}");

                if (!await AuthManager.EnsureValidTokenAsync())
                {
                    ShowErrorMessage("Authentication required. Please log in again.");
                    return;
                }

                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    ShowErrorMessage("Authentication token not available. Please log in again.");
                    return;
                }

                PatientRecordItem patientRecord = null;

                if (!string.IsNullOrEmpty(activity.PatientId))
                {
                    patientRecord = await _patientService.GetPatientByIdAsync(authToken, activity.PatientId);

                    if (patientRecord != null)
                    {
                        Debug.WriteLine($"Found patient record by ID, navigating to details page");
                        HideDashboardContent();
                        ContentFrame.Navigate(typeof(PatientDetailsPage), patientRecord);
                        return;
                    }
                }

                var allPatients = await _patientService.GetAllPatientsAsync(authToken);
                var matchingPatient = allPatients?.FirstOrDefault(p =>
                    $"{p.FirstName} {p.LastName}".Trim().Equals(activity.PatientName, StringComparison.OrdinalIgnoreCase));

                if (matchingPatient != null)
                {
                    Debug.WriteLine($"Found matching patient by name, navigating to details page");
                    HideDashboardContent();
                    ContentFrame.Navigate(typeof(PatientDetailsPage), matchingPatient);
                }
                else
                {
                    ShowErrorMessage($"Patient '{activity.PatientName}' not found in database.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in NavigateToPatientDetailsPageAsync: {ex.Message}");

                if (ex.Message.Contains("Forbidden") || ex.Message.Contains("PERMISSION_DENIED"))
                {
                    if (await AuthManager.RefreshTokenAsync())
                    {
                        await NavigateToPatientDetailsPageAsync(activity);
                    }
                    else
                    {
                        ShowErrorMessage("Authentication failed. Please log in again.");
                    }
                }
                else
                {
                    ShowErrorMessage($"Error loading patient details: {ex.Message}");
                }
            }
        }

     
        /// <summary>
        /// Show chat popup
        /// </summary>
        private async Task ShowChatPopup(PatientActivity activity)
        {
            try
            {
                ChatPatientName.Text = activity.PatientName;
                ChatPatientInitials.Text = GetPatientInitials(activity.PatientName);
                TypingPatientInitials.Text = GetPatientInitials(activity.PatientName);
                ChatStatus.Text = "Online";

                ChatPopup.IsOpen = true;
                MessageInput.Focus(FocusState.Keyboard);

                Debug.WriteLine($"Chat popup opened for {activity.PatientName}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing chat popup: {ex.Message}");
                ShowErrorMessage($"Error opening chat: {ex.Message}");
            }
        }

        private string GetPatientInitials(string patientName)
        {
            if (string.IsNullOrEmpty(patientName)) return "P";

            var names = patientName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (names.Length >= 2)
            {
                return $"{names[0][0]}{names[1][0]}".ToUpper();
            }
            return names[0][0].ToString().ToUpper();
        }

        #endregion

        #region Chat Event Handlers

        //private void CloseChatPopup_Click(object sender, RoutedEventArgs e)
        //{
        //    ChatPopup.IsOpen = false;
        //    _currentChatSession = null;
        //    MessageInput.Text = "";
        //}

        private void MessageInput_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter &&
                !e.KeyStatus.IsMenuKeyDown &&
                !string.IsNullOrWhiteSpace(MessageInput.Text))
            {
                SendCurrentMessage();
                e.Handled = true;
            }
        }

        private void SendMessage_Click(object sender, RoutedEventArgs e)
        {
            SendCurrentMessage();
        }

        private void AddMessageToChat(string message, bool isFromDoctor, DateTime timestamp)
        {
            var messageGrid = new Grid();

            var messageBorder = new Border
            {
                CornerRadius = new CornerRadius(12, 12, isFromDoctor ? 4 : 12, isFromDoctor ? 12 : 4),
                Padding = new Thickness(12, 8, 12, 8),
                MaxWidth = 280,
                HorizontalAlignment = isFromDoctor ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Background = isFromDoctor
                    ? (Brush)Application.Current.Resources["SystemControlBackgroundAccentBrush"]
                    : (Brush)Application.Current.Resources["SystemControlBackgroundAltMediumBrush"]
            };

            var messagePanel = new StackPanel();

            var messageText = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
                Foreground = isFromDoctor ? new SolidColorBrush(Microsoft.UI.Colors.White) : null
            };

            var timeText = new TextBlock
            {
                Text = timestamp.ToString("h:mm tt"),
                FontSize = 10,
                Opacity = isFromDoctor ? 0.8 : 0.6,
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = isFromDoctor ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Foreground = isFromDoctor ? new SolidColorBrush(Microsoft.UI.Colors.White) : null
            };

            messagePanel.Children.Add(messageText);
            messagePanel.Children.Add(timeText);
            messageBorder.Child = messagePanel;
            messageGrid.Children.Add(messageBorder);

            ChatMessagesPanel.Children.Add(messageGrid);
        }

        private void ShowTypingIndicator(bool show)
        {
            TypingIndicator.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                ScrollChatToBottom();
            }
        }

        private void ScrollChatToBottom()
        {
            ChatScrollViewer.UpdateLayout();
            ChatScrollViewer.ScrollToVerticalOffset(ChatScrollViewer.ScrollableHeight);
        }

        private void StartVideoCall_Click(object sender, RoutedEventArgs e)
        {
            ShowInfoMessage($"Video call feature would be implemented here.\n\nStarting video call with {_currentChatSession?.PatientName}...");
        }

        private void AttachFile_Click(object sender, RoutedEventArgs e)
        {
            ShowInfoMessage("File attachment feature would be implemented here.");
        }

        private void VoiceMessage_Click(object sender, RoutedEventArgs e)
        {
            ShowInfoMessage("Voice message feature would be implemented here.");
        }

        #endregion

        #region Notification Handlers

        private async void NotificationButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Debug.WriteLine("═══════════════════════════════════");
                Debug.WriteLine("🔔 Notification button clicked");
                Debug.WriteLine($"   Current Specialist: {_currentSpecialist?.FullName ?? "NULL"}");
                Debug.WriteLine($"   Specialist UserId: {_currentSpecialist?.UserId ?? "NULL"}");
                Debug.WriteLine("═══════════════════════════════════");

                await LoadPendingPatientNotifications();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error opening notifications: {ex.Message}");
                ShowErrorMessage($"Error loading notifications: {ex.Message}");
            }
        }
        private async void PendingPatient_ItemClick(object sender, ItemClickEventArgs e)
        {
            try
            {
                var pendingPatient = e.ClickedItem as PendingPatientNotification;
                if (pendingPatient != null)
                {
                    Debug.WriteLine($"Pending patient clicked: {pendingPatient.PatientName}");
                    await NavigateToPendingPatient(pendingPatient);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error handling pending patient click: {ex.Message}");
                ShowErrorMessage($"Error navigating to patient: {ex.Message}");
            }
        }

        private void MarkAllRead_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Debug.WriteLine("Marking all notifications as read");

                if (NotificationBadge != null)
                {
                    NotificationBadge.Visibility = Visibility.Collapsed;
                    NotificationCount.Text = "0";
                }

                if (PendingPatientsListView != null)
                {
                    PendingPatientsListView.ItemsSource = null;
                }

                ShowInfoMessage("All notifications marked as read.");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error marking notifications as read: {ex.Message}");
            }
        }

        private void ViewAllNotifications_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Debug.WriteLine("Navigating to all notifications page");
                ShowInfoMessage("All notifications page would open here in a full implementation.");
                ShowDashboardContent();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error navigating to notifications: {ex.Message}");
            }
        }

        private async Task LoadPendingPatientNotifications()
        {
            try
            {
                Debug.WriteLine("═══════════════════════════════════");
                Debug.WriteLine("🔔 Loading pending patient notifications...");

                var pendingNotifications = new List<PendingPatientNotification>();

                if (_currentSpecialist == null)
                {
                    Debug.WriteLine("❌ Current specialist is null, cannot load notifications");
                    return;
                }

                Debug.WriteLine($"✅ Current specialist: {_currentSpecialist.FullName} (ID: {_currentSpecialist.UserId})");

                var authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("❌ Auth token is null or empty");
                    return;
                }

                var allPatients = await _patientService.GetAllPatientsAsync(authToken);

                if (allPatients == null || !allPatients.Any())
                {
                    Debug.WriteLine("❌ No patients found in database");
                    return;
                }

                Debug.WriteLine($"📊 Total patients in database: {allPatients.Count}");

                // ✅ CRITICAL DEBUG: Let's see what AssignedDoctorId values we actually have
                foreach (var p in allPatients)
                {
                    Debug.WriteLine($"Patient {p.PatientName}:");
                    Debug.WriteLine($"   AssignedDoctorId property value: '{p.AssignedDoctorId ?? "NULL"}'");
                    Debug.WriteLine($"   Status: {p.Status}");
                    Debug.WriteLine($"   IsAccepted: {p.IsAccepted}");
                }

                // Let's try a more lenient filter first
                var assignedToMe = allPatients.Where(p =>
                    !string.IsNullOrEmpty(p.AssignedDoctorId) &&
                    p.AssignedDoctorId == _currentSpecialist.UserId
                ).ToList();

                Debug.WriteLine($"📊 Patients with my AssignedDoctorId: {assignedToMe.Count}");

                // Now filter for pending only
                var pendingPatients = allPatients
                    .Where(p =>
                        !p.IsDraft &&
                        !string.IsNullOrEmpty(p.AssignedDoctorId) &&
                        p.AssignedDoctorId == _currentSpecialist.UserId &&
                        p.IsAccepted == false &&
                        p.Status == "Awaiting Specialist Acceptance"
                    )
                    .OrderByDescending(p => p.AllocatedDate ?? p.LastUpdated)
                    .ToList();

                Debug.WriteLine($"✅ Filtered pending patients: {pendingPatients.Count}");

                if (pendingPatients.Count == 0)
                {
                    Debug.WriteLine("⚠️ No pending patients found. Checking why...");

                    // Check each condition separately
                    var notDraft = allPatients.Where(p => !p.IsDraft).ToList();
                    Debug.WriteLine($"   Patients not draft: {notDraft.Count}");

                    var hasAssignedDoctor = allPatients.Where(p => !string.IsNullOrEmpty(p.AssignedDoctorId)).ToList();
                    Debug.WriteLine($"   Patients with AssignedDoctorId: {hasAssignedDoctor.Count}");

                    var matchingDoctor = allPatients.Where(p => p.AssignedDoctorId == _currentSpecialist.UserId).ToList();
                    Debug.WriteLine($"   Patients with matching doctor ID: {matchingDoctor.Count}");

                    var notAccepted = allPatients.Where(p => p.IsAccepted == false).ToList();
                    Debug.WriteLine($"   Patients not accepted: {notAccepted.Count}");

                    var awaitingStatus = allPatients.Where(p => p.Status == "Awaiting Specialist Acceptance").ToList();
                    Debug.WriteLine($"   Patients with awaiting status: {awaitingStatus.Count}");
                }

                foreach (var patient in pendingPatients)
                {
                    var notification = CreateNotificationFromPatient(patient);
                    if (notification != null)
                    {
                        pendingNotifications.Add(notification);
                        Debug.WriteLine($"   ✅ Created notification for: {patient.PatientName}");
                    }
                }

                this.DispatcherQueue.TryEnqueue(() =>
                {
                    PendingPatientsListView.ItemsSource = pendingNotifications;

                    if (pendingNotifications.Count > 0)
                    {
                        NotificationBadge.Visibility = Visibility.Visible;
                        NotificationCount.Text = pendingNotifications.Count.ToString();
                        Debug.WriteLine($"🔔 Showing {pendingNotifications.Count} notifications in badge");
                    }
                    else
                    {
                        NotificationBadge.Visibility = Visibility.Collapsed;
                        NotificationCount.Text = "0";
                        Debug.WriteLine("🔔 No pending notifications to show");
                    }
                });

                Debug.WriteLine("═══════════════════════════════════");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error loading pending notifications: {ex.Message}");
                Debug.WriteLine($"   Stack: {ex.StackTrace}");
            }
        }
        private PendingPatientNotification CreateNotificationFromPatient(PatientRecordItem patient)
        {
            if (patient == null) return null;

            try
            {
                var timeAgo = CalculateTimeAgo(patient.LastUpdated);
                var priority = DeterminePriority(patient);
                var priorityColor = GetPriorityColor(priority);
                var initials = GenerateInitials(patient.FirstName, patient.LastName);
                var referralType = DetermineNotificationReferralType(patient);

                return new PendingPatientNotification
                {
                    PatientName = patient.FullName,
                    ReferralType = referralType,
                    TimeAgo = timeAgo,
                    Priority = priority,
                    PriorityColor = priorityColor,
                    InitialsText = initials,
                    PatientId = patient.PatientId,
                    Severity = patient.Severity,
                    PrimaryComplaint = patient.PrimaryComplaint,
                    ChiefComplaint = patient.ChiefComplaint
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating notification for patient {patient.FullName}: {ex.Message}");
                return null;
            }
        }

        private string CalculateTimeAgo(DateTime lastUpdated)
        {
            var timeSpan = DateTime.Now - lastUpdated;

            if (timeSpan.TotalMinutes < 1)
                return "Just now";
            else if (timeSpan.TotalMinutes < 60)
                return $"{(int)timeSpan.TotalMinutes} minute{((int)timeSpan.TotalMinutes != 1 ? "s" : "")} ago";
            else if (timeSpan.TotalHours < 24)
                return $"{(int)timeSpan.TotalHours} hour{((int)timeSpan.TotalHours != 1 ? "s" : "")} ago";
            else if (timeSpan.TotalDays < 7)
                return $"{(int)timeSpan.TotalDays} day{((int)timeSpan.TotalDays != 1 ? "s" : "")} ago";
            else
                return lastUpdated.ToString("MMM dd, yyyy");
        }

        private string DetermineNotificationReferralType(PatientRecordItem patient)
        {
            if (!string.IsNullOrEmpty(patient.ReferralReason))
                return patient.ReferralReason;

            if (patient.Severity >= 8)
                return "Urgent Patient Allocation";
            else if (patient.Severity >= 5)
                return "High Priority Allocation";

            if (_currentSpecialist?.Department != null)
                return $"{_currentSpecialist.Department} Department Allocation";

            return "Patient Allocation";
        }

        private string DeterminePriority(PatientRecordItem patient)
        {
            if (!string.IsNullOrEmpty(patient.Priority))
                return patient.Priority;

            if (patient.Severity >= 8)
                return "Urgent";
            else if (patient.Severity >= 5)
                return "High";
            else
                return "Normal";
        }

        private SolidColorBrush GetPriorityColor(string priority)
        {
            return priority?.ToLower() switch
            {
                "urgent" => new SolidColorBrush(Microsoft.UI.Colors.DarkRed),
                "high" => new SolidColorBrush(Microsoft.UI.Colors.Red),
                "normal" => new SolidColorBrush(Microsoft.UI.Colors.Green),
                "low" => new SolidColorBrush(Microsoft.UI.Colors.Gray),
                _ => new SolidColorBrush(Microsoft.UI.Colors.Blue)
            };
        }

        private string GenerateInitials(string firstName, string lastName)
        {
            var firstInitial = !string.IsNullOrEmpty(firstName) ? firstName[0].ToString().ToUpper() : "";
            var lastInitial = !string.IsNullOrEmpty(lastName) ? lastName[0].ToString().ToUpper() : "";
            return $"{firstInitial}{lastInitial}";
        }

        #endregion

        #region Other UI Event Handlers

        private void UserProfileButton_Click(object sender, RoutedEventArgs e)
        {
            Debug.WriteLine("User profile button clicked");

            if (_currentSpecialist != null)
            {
                ShowInfoMessage($"Dr. {_currentSpecialist.FullName}\n{_currentSpecialist.Department} Department\n{_currentSpecialist.PrimaryOrganization}");
            }
            else
            {
                var currentUser = AuthManager.CurrentUser;
                if (currentUser != null)
                {
                    ShowInfoMessage($"User: {currentUser.DisplayName ?? currentUser.Email}\nRole: {currentUser.Role}");
                }
            }
        }

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                string queryText = sender.Text;
                if (!string.IsNullOrEmpty(queryText) && _recentActivities.Any())
                {
                    var suggestions = _recentActivities
                        .Where(a => a.PatientName.Contains(queryText, StringComparison.OrdinalIgnoreCase))
                        .Select(a => a.PatientName)
                        .Distinct()
                        .Take(5)
                        .ToList();

                    sender.ItemsSource = suggestions;
                }
            }
        }

        private void SearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        {
            var selectedPatientName = args.SelectedItem.ToString();
            var matchingActivity = _recentActivities.FirstOrDefault(a => a.PatientName == selectedPatientName);

            if (matchingActivity != null && !string.IsNullOrEmpty(matchingActivity.PatientId))
            {
                HideDashboardContent();
                // Navigate to patient details if you have a PatientDetailPage
            }
        }

        private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            string query = args.QueryText;
            if (!string.IsNullOrEmpty(query))
            {
                var matchingActivity = _recentActivities.FirstOrDefault(a =>
                    a.PatientName.Contains(query, StringComparison.OrdinalIgnoreCase));

                if (matchingActivity != null && !string.IsNullOrEmpty(matchingActivity.PatientId))
                {
                    HideDashboardContent();
                    // Navigate to patient details if you have a PatientDetailPage
                }
                else
                {
                    ShowInfoMessage($"No patient found matching '{query}'");
                }
            }
        }

        private async void LogoutMenuFlyoutItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Debug.WriteLine("Logging out user...");

                // Show confirmation dialog
                var confirmDialog = new ContentDialog
                {
                    Title = "Logout",
                    Content = "Are you sure you want to logout?",
                    PrimaryButtonText = "Logout",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.XamlRoot
                };

                var result = await confirmDialog.ShowAsync();

                if (result != ContentDialogResult.Primary)
                    return;

                // Dispose services first to prevent memory leaks
                _specialistService?.Dispose();
                _patientService?.Dispose();
                _patientChatService?.Dispose();
                _typingTimer?.Stop();


                // Sign out from authentication
                await AuthManager.SignOutAsync();

                // Get the current window
                var currentWindow = App.GetMainWindow();

                // Create and show the new login window FIRST
                var loginWindow = new MainWindow();
                loginWindow.Activate();

                // Small delay to ensure new window is fully shown
                await Task.Delay(100);

                // Close the current window AFTER the new one is shown
                if (currentWindow != null)
                {
                    currentWindow.Close();
                }

                Debug.WriteLine("Logout completed successfully");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error during logout: {ex.Message}");
                ShowErrorMessage($"Error during logout: {ex.Message}");
            }
        }
        #endregion

        #region Patient Assignment Dialog Methods

        private async Task NavigateToPendingPatient(PendingPatientNotification pendingPatient)
        {
            try
            {
                NotificationFlyout.Hide();

                // ✅ ADD THIS LINE - Set the current patient ID for documents
                _currentPatientIdForDocuments = pendingPatient.PatientId;

                var activity = new PatientActivity
                {
                    PatientName = pendingPatient.PatientName,
                    ActivityDescription = $"{pendingPatient.ReferralType} - {pendingPatient.Priority} Priority",
                    ActivityTime = pendingPatient.TimeAgo,
                    ProfileImage = "/Assets/default-patient.png",
                    PatientId = pendingPatient.PatientId
                };

                PatientRecordItem patient = null;
                if (!string.IsNullOrEmpty(pendingPatient.PatientId))
                {
                    string authToken = await AuthManager.GetIdTokenAsync();
                    if (!string.IsNullOrEmpty(authToken))
                    {
                        patient = await _patientService.GetPatientFromFirebaseAsync(pendingPatient.PatientId, authToken);
                    }
                }

                await ShowPatientDetailsDialog(patient, activity);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error navigating to pending patient: {ex.Message}");
                ShowErrorMessage($"Error loading patient details: {ex.Message}");
            }
        }

        private async Task ShowPatientDetailsDialog(PatientRecordItem patient, PatientActivity activity)
        {
            try
            {
                _selectedActivity = activity;
                _documentsLoaded = false; // ✅ RESET the flag each time dialog opens

                // Populate dialog with patient data
                if (patient != null)
                {
                    PopulateDialogWithPatientData(patient);

                    // ✅ REMOVE OR COMMENT OUT THIS LINE:
                    // await LoadPatientDocuments(patient.PatientId);

                    // ✅ INSTEAD - just store the patient ID for lazy loading
                    _currentPatientIdForDocuments = patient.PatientId;
                }
                else
                {
                    PopulateDialogWithActivityData(activity);
                }

                var result = await PatientDetailsDialog.ShowAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing patient details: {ex.Message}");
                ShowErrorMessage($"Error loading patient details: {ex.Message}");
            }
        }

        /// <summary>
        /// Enhanced method to populate dialog with complete patient data
        /// </summary>
        private void PopulateDialogWithPatientData(PatientRecordItem patient)
        {
            try
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    // Log access for HIPAA compliance
                    LogPatientAccessAsync(patient.PatientId, "Viewed from notification");

                    // === HEADER INFORMATION ===
                    PatientNameDialog.Text = $"{patient.FirstName} {patient.LastName}".Trim();
                    PatientIdDialog.Text = $"ID: {patient.PatientId}";
                    PatientAgeDialog.Text = $"Age: {CalculateAge(patient.DateOfBirth)}";
                    PatientGenderDialog.Text = $"Gender: {patient.Gender ?? "Not specified"}";

                    // Update status
                    PatientStatusDialog.Text = patient.Status ?? "Pending Review";

                    // === PERSONAL INFORMATION TAB ===

                    // Contact Information
                    PatientPhoneDialog.Text = !string.IsNullOrEmpty(patient.Phone)
                        ? patient.Phone
                        : "Not provided";

                    PatientEmailDialog.Text = !string.IsNullOrEmpty(patient.Email)
                        ? patient.Email
                        : "Not provided";

                    // Build full address
                    var addressParts = new List<string>();
                    if (!string.IsNullOrEmpty(patient.AddressLine1)) addressParts.Add(patient.AddressLine1);
                    if (!string.IsNullOrEmpty(patient.AddressLine2)) addressParts.Add(patient.AddressLine2);
                    if (!string.IsNullOrEmpty(patient.City)) addressParts.Add(patient.City);
                    if (!string.IsNullOrEmpty(patient.State)) addressParts.Add(patient.State);
                    if (!string.IsNullOrEmpty(patient.ZipCode)) addressParts.Add(patient.ZipCode);

                    PatientAddressDialog.Text = addressParts.Any()
                        ? string.Join(", ", addressParts)
                        : "Address not provided";

                    // Emergency Contact
                    EmergencyContactNameDialog.Text = !string.IsNullOrEmpty(patient.EmergencyContactName)
                        ? patient.EmergencyContactName
                        : "Not provided";

                    EmergencyContactPhoneDialog.Text = !string.IsNullOrEmpty(patient.EmergencyContactPhone)
                        ? patient.EmergencyContactPhone
                        : "Not provided";

                    EmergencyContactRelationDialog.Text = !string.IsNullOrEmpty(patient.EmergencyContactRelationship)
                        ? patient.EmergencyContactRelationship
                        : "Not specified";

                    // Insurance Information
                    InsuranceProviderDialog.Text = !string.IsNullOrEmpty(patient.InsuranceProvider)
                        ? patient.InsuranceProvider
                        : "No insurance on file";

                    PolicyNumberDialog.Text = !string.IsNullOrEmpty(patient.PolicyNumber)
                        ? patient.PolicyNumber
                        : "N/A";

                    GroupNumberDialog.Text = !string.IsNullOrEmpty(patient.GroupNumber)
                        ? patient.GroupNumber
                        : "N/A";

                    // === MEDICAL HISTORY TAB ===

                    // Current Complaint
                    PrimaryComplaintDialog.Text = !string.IsNullOrEmpty(patient.PrimaryComplaint)
                        ? patient.PrimaryComplaint
                        : (!string.IsNullOrEmpty(patient.ChiefComplaint)
                            ? patient.ChiefComplaint
                            : "No complaint recorded");

                    // Severity (1-10 scale)
                    SeverityDialog.Text = patient.Severity > 0
                        ? $"{patient.Severity}/10"
                        : "Not assessed";

                    // Apply color coding based on severity
                    if (patient.Severity >= 8)
                        SeverityDialog.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
                    else if (patient.Severity >= 5)
                        SeverityDialog.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Orange);
                    else
                        SeverityDialog.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Green);

                    // Onset Date
                    OnsetDateDialog.Text = patient.OnsetDate != DateTime.MinValue
                        ? patient.OnsetDate.ToString("MMM dd, yyyy")
                        : "Not specified";

                    // Medical History
                    MedicalHistoryDialog.Text = !string.IsNullOrEmpty(patient.MedicalHistory)
                        ? patient.MedicalHistory
                        : "No medical history recorded";

                    // Current Medications
                    var medications = new List<string>();
                    if (!string.IsNullOrEmpty(patient.CurrentMedications))
                        medications.Add(patient.CurrentMedications);
                    if (!string.IsNullOrEmpty(patient.Medications))
                        medications.Add(patient.Medications);

                    CurrentMedicationsDialog.Text = medications.Any()
                        ? string.Join("\n• ", medications.Select(m => m.Trim()))
                        : "No current medications";

                    // Allergies (Critical Information)
                    AllergiesDialog.Text = !string.IsNullOrEmpty(patient.Allergies)
                        ? patient.Allergies
                        : "No known allergies";

                    // Family History
                    FamilyHistoryDialog.Text = !string.IsNullOrEmpty(patient.FamilyHistory)
                        ? patient.FamilyHistory
                        : "No family history recorded";

                    // === REFERRAL DETAILS TAB ===

                    // Referral Type
                    ReferralTypeDialog.Text = !string.IsNullOrEmpty(patient.ReferralReason)
                        ? patient.ReferralReason
                        : "General Consultation";

                    // Referring Physician
                    ReferringPhysicianDialog.Text = !string.IsNullOrEmpty(patient.PrimaryPhysician)
                        ? patient.PrimaryPhysician
                        : "Not specified";

                    // Referral Date
                    ReferralDateDialog.Text = patient.CreatedDate != DateTime.MinValue
                        ? patient.CreatedDate.ToString("MMM dd, yyyy")
                        : "Not available";

                    // Priority Badge
                    string priority = DeterminePriority(patient);
                    PriorityTextDialog.Text = priority;
                    PriorityBadgeDialog.Background = GetPriorityBrush(priority);

                    // Referral Reason
                    ReferralReasonDialog.Text = !string.IsNullOrEmpty(patient.ReferralReason)
                        ? patient.ReferralReason
                        : "No specific referral reason provided";

                    // Additional Notes
                    AdditionalNotesDialog.Text = !string.IsNullOrEmpty(patient.AdditionalNotes)
                        ? patient.AdditionalNotes
                        : "No additional notes";

                    Debug.WriteLine($"✅ Patient dialog populated with complete information for {patient.PatientId}");
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error populating patient dialog: {ex.Message}");
                ShowErrorMessage($"Error displaying patient information: {ex.Message}");
            }
        }

        /// <summary>
        /// Get priority brush based on priority level
        /// </summary>
        private SolidColorBrush GetPriorityBrush(string priority)
        {
            return priority?.ToLower() switch
            {
                "urgent" => new SolidColorBrush(Microsoft.UI.Colors.DarkRed),
                "high" => new SolidColorBrush(Microsoft.UI.Colors.Red),
                "normal" => new SolidColorBrush(Microsoft.UI.Colors.Green),
                "low" => new SolidColorBrush(Microsoft.UI.Colors.Gray),
                _ => new SolidColorBrush(Microsoft.UI.Colors.Blue)
            };
        }

        /// <summary>
        /// Log patient access for HIPAA compliance and audit trail
        /// </summary>
        private async Task LogPatientAccessAsync(string patientId, string action)
        {
            try
            {
                var currentUser = AuthManager.CurrentUser;
                if (currentUser == null) return;

                var auditLog = new Dictionary<string, object>
                {
                    ["timestamp"] = DateTime.UtcNow,
                    ["userId"] = currentUser.UserId,
                    ["userEmail"] = currentUser.Email,
                    ["userRole"] = currentUser.Role.ToString(),
                    ["patientId"] = patientId,
                    ["action"] = action,
                    ["accessType"] = "View Patient Details",
                    ["ipAddress"] = "System", // You can capture actual IP if needed
                    ["deviceInfo"] = "Windows Desktop Application"
                };

                // Save to Firestore audit log collection
                var db = FirestoreDb.Create("emr-sytem");
                await db.Collection("auditLogs")
                        .Document()
                        .SetAsync(auditLog);

                Debug.WriteLine($"✅ Patient access logged: {currentUser.Email} viewed {patientId}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"⚠️ Failed to log patient access: {ex.Message}");
                // Don't throw - logging failure shouldn't stop the workflow
            }
        }
        private void PopulateDialogWithActivityData(PatientActivity activity)
        {
            this.DispatcherQueue.TryEnqueue(() =>
            {
                PatientNameDialog.Text = activity.PatientName;
                PatientIdDialog.Text = $"ID: {activity.PatientId ?? "Not available"}";
                PatientAgeDialog.Text = "Age: Not available";
                PatientGenderDialog.Text = "Gender: Not available";
            });
        }

        private string CalculateAge(DateTime? dateOfBirth)
        {
            if (!dateOfBirth.HasValue || dateOfBirth.Value == DateTime.MinValue)
                return "Not specified";

            try
            {
                var today = DateTime.Today;
                var age = today.Year - dateOfBirth.Value.Year;

                if (dateOfBirth.Value.Date > today.AddYears(-age))
                    age--;

                return $"{age} years";
            }
            catch
            {
                return "Not specified";
            }
        }

        private async void AcceptPatient_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            try
            {
                Debug.WriteLine($"Accept Patient button clicked for: {_selectedActivity?.PatientName}");
                args.Cancel = true;

                if (_selectedActivity == null)
                {
                    sender.Hide();
                    ShowErrorMessage("No patient selected for acceptance.");
                    return;
                }

                // Show processing state
                sender.PrimaryButtonText = "Processing...";
                sender.IsPrimaryButtonEnabled = false;
                sender.IsSecondaryButtonEnabled = false;

                // Perform the acceptance operation
                bool success = await AcceptPatientAssignment(_selectedActivity.PatientId, _selectedActivity.PatientName);

                // ✅ FIX: ALWAYS reset button states before hiding dialog
                sender.PrimaryButtonText = "Accept Patient";
                sender.IsPrimaryButtonEnabled = true;
                sender.IsSecondaryButtonEnabled = true;

                if (success)
                {
                    sender.Hide();  // Now safe to hide - buttons are reset
                    await RefreshDashboardData();

                    ShowInfoMessage($"Patient {_selectedActivity.PatientName} has been successfully accepted and assigned to your care.\n\n" +
                                  "You can now:\n" +
                                  "• Start chatting with the patient using the Chat button\n" +
                                  "• Schedule appointments\n" +
                                  "• Access medical records");
                }
                else
                {
                    ShowErrorMessage("Failed to accept patient assignment. Please try again.");
                    // Buttons already reset above
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error accepting patient: {ex.Message}");

                // ✅ FIX: Also reset on exception
                sender.PrimaryButtonText = "Accept Patient";
                sender.IsPrimaryButtonEnabled = true;
                sender.IsSecondaryButtonEnabled = true;

                ShowErrorMessage($"Error accepting patient: {ex.Message}");
            }
        }
        /// <summary>
        /// ✅ NEW: Properly accept patient and update database
        /// </summary>
        private async Task<bool> AcceptPatientAssignment(string patientId, string patientName)
        {
            try
            {
                Debug.WriteLine($"🔄 Accepting patient: {patientName} (ID: {patientId})");

                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("❌ No auth token available");
                    return false;
                }

                if (_currentSpecialist == null)
                {
                    Debug.WriteLine("❌ No current specialist");
                    return false;
                }

                // ✅ CRITICAL: Update patient record in Firestore with all required fields
                var updateData = new Dictionary<string, object>
                {
                    ["status"] = "Assigned",                          // ✅ Change status
                    ["isAccepted"] = true,                            // ✅ Mark as accepted
                    ["acceptedDate"] = DateTime.UtcNow,               // ✅ Record acceptance time
                    ["assignedDoctorId"] = _currentSpecialist.UserId, // ✅ Confirm assignment
                    ["primaryPhysician"] = _currentSpecialist.FullName,
                    ["lastUpdated"] = DateTime.UtcNow
                };

                // ✅ Remove the "fromOrigin" field so patient doesn't appear as notification anymore
                updateData["fromOrigin"] = FieldValue.Delete;
                updateData["FromOrigin"] = FieldValue.Delete;

                // Update patient in database
                bool patientUpdated = await _patientService.UpdatePatientAsync(authToken, patientId, updateData);

                if (!patientUpdated)
                {
                    Debug.WriteLine("❌ Failed to update patient record");
                    return false;
                }

                Debug.WriteLine("✅ Patient record updated successfully");

                // ✅ Update specialist's patient count
                using (var specialistService = new FirebaseSpecialistService())
                {
                    await specialistService.UpdateSpecialistAssignmentAsync(
                        _currentSpecialist.UserId,
                        patientId,
                        patientName,
                        "General Consultation"
                    );
                }

                Debug.WriteLine("✅ Specialist assignment updated");

                // ✅ Update doctor patient count
                await UpdateDoctorPatientCount(authToken);

                Debug.WriteLine($"✅ Patient {patientName} successfully accepted!");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"❌ Error accepting patient: {ex.Message}");
                Debug.WriteLine($"Stack trace: {ex.StackTrace}");
                return false;
            }
        }


        // FIXED VERSION - Option 1: Defer dialog closing with proper deferral
        private async void DeclinePatient_Click(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            try
            {
                Debug.WriteLine("═══════════════════════════════════");
                Debug.WriteLine("🔴 DECLINE BUTTON CLICKED");
                Debug.WriteLine($"Patient: {_selectedActivity?.PatientName ?? "NULL"}");
                Debug.WriteLine($"Patient ID: {_selectedActivity?.PatientId ?? "NULL"}");

                // Prevent auto-close
                args.Cancel = true;

                if (_selectedActivity == null)
                {
                    Debug.WriteLine("❌ ERROR: _selectedActivity is null");
                    ShowErrorMessage("No patient selected for declining.");
                    sender.Hide();
                    return;
                }

                // ⭐ CRITICAL FIX: Close PatientDetailsDialog FIRST
                Debug.WriteLine("✅ Hiding PatientDetailsDialog...");
                sender.Hide();

                // Wait for dialog to fully close (prevents ContentDialog conflict)
                await Task.Delay(200);

                // Now show confirmation dialog (no conflict!)
                Debug.WriteLine("✅ Showing confirmation dialog...");
                var confirmDialog = new ContentDialog()
                {
                    Title = "Confirm Decline Patient",
                    Content = $"Are you sure you want to decline {_selectedActivity.PatientName}?\n\n" +
                             "This patient will be removed from your queue and returned to the coordinator for reassignment.",
                    PrimaryButtonText = "Yes, Decline",
                    SecondaryButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Secondary,
                    XamlRoot = this.XamlRoot
                };

                var confirmResult = await confirmDialog.ShowAsync();

                Debug.WriteLine($"Confirmation result: {confirmResult}");

                if (confirmResult != ContentDialogResult.Primary)
                {
                    Debug.WriteLine("⚠️ User cancelled decline");
                    return; // User cancelled
                }

                // User confirmed - proceed with decline
                Debug.WriteLine($"⏳ Proceeding to decline patient...");
                Debug.WriteLine($"   Patient ID: {_selectedActivity.PatientId}");
                Debug.WriteLine($"   Patient Name: {_selectedActivity.PatientName}");

                bool success = await DeclinePatientAssignment(_selectedActivity.PatientId);

                Debug.WriteLine($"📊 Decline operation result: {success}");

                if (success)
                {
                    Debug.WriteLine("✅ Decline succeeded - updating UI...");

                    // Remove from the activities list
                    var patientToRemove = _recentActivities.FirstOrDefault(a =>
                        a.PatientId == _selectedActivity.PatientId);

                    if (patientToRemove != null)
                    {
                        _recentActivities.Remove(patientToRemove);
                        Debug.WriteLine("✅ Removed patient from _recentActivities");
                    }
                    else
                    {
                        Debug.WriteLine("⚠️ Patient not found in _recentActivities");
                    }

                    // Refresh the dashboard to reload data from database
                    Debug.WriteLine("🔄 Refreshing dashboard data...");
                    await RefreshDashboardData();

                    // Small delay before showing success dialog
                    await Task.Delay(100);

                    Debug.WriteLine("✅ Showing success message...");
                    var successDialog = new ContentDialog()
                    {
                        Title = "Patient Declined Successfully",
                        Content = $"{_selectedActivity.PatientName} has been declined and removed from your assignment queue.\n\n" +
                                 "The coordinator has been notified and will reassign this patient.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };

                    await successDialog.ShowAsync();

                    Debug.WriteLine("✅ DECLINE COMPLETE");
                }
                else
                {
                    Debug.WriteLine("❌ Decline failed - showing error...");

                    await Task.Delay(100);
                    var errorDialog = new ContentDialog()
                    {
                        Title = "Decline Failed",
                        Content = "Failed to decline the patient assignment. This could be due to:\n\n" +
                                 "• Network connection issues\n" +
                                 "• Database access problems\n" +
                                 "• Invalid authentication\n\n" +
                                 "Please try again or contact support if the problem persists.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };

                    await errorDialog.ShowAsync();
                }

                Debug.WriteLine("═══════════════════════════════════");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("═══════════════════════════════════");
                Debug.WriteLine("❌ EXCEPTION in DeclinePatient_Click:");
                Debug.WriteLine($"   Message: {ex.Message}");
                Debug.WriteLine($"   Stack Trace: {ex.StackTrace}");
                Debug.WriteLine("═══════════════════════════════════");

                try
                {
                    await Task.Delay(100);
                    var errorDialog = new ContentDialog()
                    {
                        Title = "Unexpected Error",
                        Content = $"An unexpected error occurred while declining the patient:\n\n{ex.Message}\n\n" +
                                 "Please try again or contact support.",
                        CloseButtonText = "OK",
                        XamlRoot = this.XamlRoot
                    };

                    await errorDialog.ShowAsync();
                }
                catch (Exception ex2)
                {
                    Debug.WriteLine($"❌ Failed to show error dialog: {ex2.Message}");
                }
            }
        }

        private async Task<bool> AssignPatientToCurrentDoctor(string patientId, string patientName)
        {
            try
            {
                var authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                {
                    Debug.WriteLine("No auth token available");
                    return false;
                }

                var currentSpecialistId = AuthManager.CurrentUser?.UserId;
                if (string.IsNullOrEmpty(currentSpecialistId))
                {
                    Debug.WriteLine("No specialist ID available for current user");
                    return false;
                }

                using (var firebaseService = new FirebaseSpecialistService())
                {
                    await firebaseService.UpdateSpecialistAssignmentAsync(
                        currentSpecialistId,
                        patientId,
                        patientName,
                        "General Consultation"
                    );
                }

                await RemovePatientFromOriginField(patientId);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in AssignPatientToCurrentDoctor: {ex.Message}");
                return false;
            }
        }

      
        private async Task<bool> DeclinePatientAssignment(string patientId)
        {
            try
            {
                if (string.IsNullOrEmpty(patientId))
                    return false;

                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                    return false;

                // Create the declined-by entry with doctor info
                var declinedByEntry = new Dictionary<string, object>
                {
                    ["doctorId"] = _currentSpecialist.UserId,
                    ["doctorName"] = _currentSpecialist.FullName,
                    ["specialty"] = _currentSpecialist.Specialty ?? "General",
                    ["declinedAt"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    ["reason"] = "Doctor declined assignment"
                };

                var updateData = new Dictionary<string, object>
                {
                    ["primaryPhysician"] = "",
                    ["assignedDoctorId"] = "",
                    ["status"] = "Declined",
                    ["declineReason"] = "Doctor declined assignment",
                    ["declineDate"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    ["lastUpdated"] = DateTime.Now,
                    ["isAccepted"] = false,
                    ["declinedBy"] = FieldValue.ArrayUnion(declinedByEntry) // ⭐ Adds to array!
                };

                bool success = await _patientService.UpdatePatientAsync(authToken, patientId, updateData);

                if (success)
                {
                    await UpdateDoctorPatientCount(authToken);
                }

                return success;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error declining patient: {ex.Message}");
                return false;
            }
        }

        private async Task UpdateDoctorPatientCount(string authToken)
        {
            try
            {
                if (_currentSpecialist == null) return;

                var allPatients = await _patientService.GetAllPatientsAsync(authToken);
                if (allPatients != null)
                {
                    int currentPatientCount = allPatients.Count(p => IsPatientAssignedToDoctor(p, _currentSpecialist));

                    var updateData = new Dictionary<string, object>
                    {
                        ["currentPatientCount"] = currentPatientCount,
                        ["lastUpdated"] = DateTime.Now
                    };

                    await _specialistService.UpdateSpecialistAsync(_currentSpecialist.SpecialistId, updateData);
                    _currentSpecialist.CurrentPatientCount = currentPatientCount;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating doctor patient count: {ex.Message}");
            }
        }

        /// <summary>
        /// Helper method to remove fromOrigin field
        /// </summary>
        private async Task RemovePatientFromOriginField(string patientId)
        {
            try
            {
                string authToken = await AuthManager.GetIdTokenAsync();
                if (string.IsNullOrEmpty(authToken))
                    return;

                var updateData = new Dictionary<string, object>
                {
                    ["fromOrigin"] = FieldValue.Delete,
                    ["FromOrigin"] = FieldValue.Delete
                };

                await _patientService.UpdatePatientAsync(authToken, patientId, updateData);
                Debug.WriteLine($"✅ Removed fromOrigin field for patient {patientId}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"⚠️ Error removing fromOrigin field: {ex.Message}");
            }
        }



        #endregion

        #region Allocation Event Handling

        private async void OnPatientAllocated(object sender, PatientAllocationEventArgs e)
        {
            try
            {
                if (_currentSpecialist != null &&
                    (e.DoctorId == _currentSpecialist.UserId || e.DoctorName.Contains(_currentSpecialist.FullName)))
                {
                    Debug.WriteLine($"Received allocation notification for current doctor: {e.PatientName}");
                    await RefreshDashboardData();
                    ShowAllocationNotification(e);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error handling allocation notification: {ex.Message}");
            }
        }

        private void ShowAllocationNotification(PatientAllocationEventArgs e)
        {
            try
            {
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    ShowInfoMessage($"New Patient Assigned: {e.PatientName}\n\nReferral Type: {e.ReferralType}\n\nThe patient will appear in your Recent Activities list.");
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing allocation notification: {ex.Message}");
            }
        }

        private async Task RefreshDashboardData()
        {
            try
            {
                Debug.WriteLine("Refreshing dashboard data due to new allocation...");

                if (_currentSpecialist != null)
                {
                    string authToken = await AuthManager.GetIdTokenAsync();
                    if (!string.IsNullOrEmpty(authToken))
                    {
                        await LoadAssignedPatientsAsync(authToken);
                        await UpdateDashboardDataAndTabs(authToken);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error refreshing dashboard: {ex.Message}");
            }
        }

        #endregion

        #region Utility Methods

        private async void ShowInfoMessage(string message)
        {
            try
            {
                var dialog = new ContentDialog()
                {
                    Title = "Information",
                    Content = message,
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };

                await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing info message: {ex.Message}");
            }
        }

        private async void ShowErrorMessage(string message)
        {
            try
            {
                await Task.Delay(100);

                var dialog = new ContentDialog()
                {
                    Title = "Error",
                    Content = message,
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };

                await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error showing error message: {ex.Message}");
            }
        }

        #endregion

        #region Cleanup


        #endregion
    }
    public static class DispatcherQueueExtensions
    {
        public static async Task EnqueueAsync(this Microsoft.UI.Dispatching.DispatcherQueue dispatcher, Action action)
        {
            var tcs = new TaskCompletionSource<bool>();

            bool enqueued = dispatcher.TryEnqueue(() =>
            {
                try
                {
                    action();
                    tcs.SetResult(true);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            });

            if (!enqueued)
            {
                tcs.SetException(new InvalidOperationException("Failed to enqueue action"));
            }

            await tcs.Task;
        }
    }

    public class DateTimeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value == null)
                return "Unknown date";

            DateTime dateTime;

            if (value is DateTime dt)
                dateTime = dt;
            else if (DateTime.TryParse(value.ToString(), out DateTime parsedDate))
                dateTime = parsedDate;
            else
                return "Unknown date";

            // Format: "MMM dd, yyyy" (e.g., "Oct 27, 2025")
            return dateTime.ToString("MMM dd, yyyy");
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotImplementedException();
        }
    }
}