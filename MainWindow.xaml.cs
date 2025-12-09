using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.IO.Ports;
using Microsoft.Win32;
using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Diagnostics.Eventing.Reader;

namespace ImaLogi
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {

        List<string> portList = [];
        List<int> samplePeriod = [10, 20, 50, 100, 200, 500, 1000, 2000, 5000];
        int selectedPeriod = 100;
        string selectedLogFile = string.Empty;

        string portImada = string.Empty;
        string portMitu = string.Empty;

        SerialPort? selectedSerialPort = null;
        SerialPort? selectedSerialPortMitu = null;

        SpinLock PortImadaLock = new();
        SpinLock PortMituLock = new();

        Timer? readTimer = null;

        bool bOpenEnabled = true;
        bool bCloseEnabled = false;
        bool bOpenEnabledMitu = true;
        bool bCloseEnabledMitu = true;
        bool isMituEnabled = false;

        bool isLogEnabled = true;
        bool bLogStartEnabled = false;
        bool bLogStopEnabled = false;

        string readCommand = "XAR";
        readonly string lineSeparator = "\r";

        ObservableCollection<string> receivedText = [];
        readonly int textMaxLines = 1000;

        StreamWriter? logWriter = null;

        public event PropertyChangedEventHandler? PropertyChanged;

        DateTime startLLogging;
        TimeSpan loggingElapsed;

        double forceData;
        double displacementData;

        public MainWindow()
        {
            PortList = [.. SerialPort.GetPortNames()];

            InitializeComponent();
        }

        public List<string> PortList { get => portList; set => portList = value; }
        public string PortImada
        {
            get => portImada;
            set
            {
                portImada = value;
                NotifyPropertyChanged();
            }
        }
        public string PortMitu
        {
            get => portMitu;
            set
            {
                portMitu = value;
                NotifyPropertyChanged();
            }
        }
        public bool IsMituEnabled
        {
            get => isMituEnabled;
            set
            {
                isMituEnabled = value;
                NotifyPropertyChanged();

                if (value)
                {
                    BOpenEnabledMitu = true;
                    BCloseEnabledMitu = false;
                }
            }
        }

        public bool BOpenEnabled 
        { 
            get => bOpenEnabled;
            set
            {
                bOpenEnabled = value;
                NotifyPropertyChanged();
            }
        }
        public bool BCloseEnabled
        {
            get => bCloseEnabled;
            set
            {
                bCloseEnabled = value;
                NotifyPropertyChanged();
            }
        }
        public bool BOpenEnabledMitu
        {
            get => bOpenEnabledMitu;
            set
            {
                bOpenEnabledMitu = value;
                NotifyPropertyChanged();
            }
        }
        public bool BCloseEnabledMitu
        {
            get => bCloseEnabledMitu;
            set
            {
                bCloseEnabledMitu = value;
                NotifyPropertyChanged();
            }
        }
        public List<int> SamplePeriod { get => samplePeriod; set => samplePeriod = value; }
        public int SelectedPeriod
        {
            get => selectedPeriod;
            set
            {
                selectedPeriod = value;
                NotifyPropertyChanged();
            }
        }
        public string ReadCommand { get => readCommand; set => readCommand = value; }
        public ObservableCollection<string> ReceivedText { get => receivedText; set => receivedText = value; }
        public string SelectedLogFile
        {
            get => selectedLogFile;
            set
            {
                selectedLogFile = value;
                NotifyPropertyChanged();
            }
        }

        public bool BLogStartEnabled
        {
            get => bLogStartEnabled;
            set
            {
                bLogStartEnabled = value;
                NotifyPropertyChanged();
            }
        }
        public bool BLogStopEnabled { get => bLogStopEnabled;
            set
            {
                bLogStopEnabled = value;
                NotifyPropertyChanged();
            }
        }
        public bool IsLogEnabled
        {
            get => isLogEnabled;
            set
            {
                isLogEnabled = value;
                NotifyPropertyChanged();
            }
        }

        public TimeSpan LoggingElapsed { get => loggingElapsed; set => loggingElapsed = value; }

        private void NotifyPropertyChanged([CallerMemberName] string PropertyName = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(PropertyName));

        private void SerialPortMitu_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                bool MituPortFree = false;
                PortMituLock.TryEnter(ref MituPortFree);
                if (!MituPortFree) return;

                if (sender is not SerialPort s) { throw new ArgumentNullException(nameof(sender), "Mitutoyo serial port is not initialized or null"); }

                /*
                 * Data reading for Mitutoyo Linear Scale
                */
                if (IsMituEnabled && !string.IsNullOrEmpty(PortMitu) && s.PortName == PortMitu)
                {
                    var rx = s.ReadLine();
                    if (rx.StartsWith("E")) { return; }

                    if (!string.IsNullOrEmpty(rx) && rx.Length == 14)
                    {
                        var rSign = rx.Substring(5, 1);
                        var rvalue = rx.Substring(6, 6);
                        var rDiv = rx.Substring(12, 1);

                        bool pResult = double.TryParse(rvalue, out double Value);
                        pResult &= double.TryParse(rDiv, out double Div);

                        if (pResult)
                        {
                            Value = Value / Math.Pow(10D, Div);
                            displacementData = Value * (rSign == "8" ? -1D : 1D);
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
            finally
            {
                //Flag MituPort free
                PortMituLock.Exit();
            }
        }

        private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {

                bool ImadaPortFree = false;
                PortImadaLock.TryEnter(ref ImadaPortFree);
                if (!ImadaPortFree) return;

                if (sender is not SerialPort s) { throw new ArgumentNullException(nameof(sender), "Serial port is not initialized or null"); }

                /*
                 * Data reading for Imada Force Gauge
                */
                if (!string.IsNullOrEmpty(PortImada) && s.PortName == PortImada)
                {
                    var rxLines = s.ReadLine();

                    if (!string.IsNullOrEmpty(rxLines) && rxLines.Length == 20)
                    {
                        var rxForce = rxLines.Substring(1, 6);
                        var rxDisp = rxLines.Substring(7, 10);

                        if (double.TryParse(rxForce, out double pForce))
                        {
                            forceData = pForce;
                        }


                        if (!IsMituEnabled && double.TryParse(rxDisp, out double pDisp))
                        {
                            displacementData = pDisp;
                        }
                    }
                }


                // Write the log
                var wr = new StringBuilder();
                wr.AppendFormat(@"""{0}"",""{1}"",""{2}""", LoggingElapsed.ToString(@"h\:mm\:ss\.ff"), forceData, displacementData);


                Dispatcher.Invoke(new Action(() =>
                {
                    ReceivedText.Add(wr.ToString());

                    if (ReceivedText.Count > textMaxLines) { ReceivedText.RemoveAt(0); }

                    if (logWriter != null)
                    {
                        logWriter.WriteLine(wr.ToString());
                    }

                }));

                lvLog.Dispatcher.Invoke(new Action(() =>
                {
                    lvLog.ScrollIntoView(wr.ToString());

                }));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
            finally
            {
                // Flag ImadaPort resource free
                PortImadaLock.Exit();
            }
        }

        private void BtnPortOpen_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(PortImada)) { throw new Exception("Selected Port is not valid!"); }

                selectedSerialPort = new SerialPort(PortImada)
                {
                    Parity = Parity.None,
                    DataBits = 8,
                    StopBits = StopBits.One,
                    BaudRate = 19200,
                    NewLine = lineSeparator,
                    DtrEnable = true
                };
                selectedSerialPort.DataReceived += SerialPort_DataReceived;

                selectedSerialPort.Open();

                if (!selectedSerialPort.IsOpen) { throw new Exception("Serial Port can't be opened!"); }

                BOpenEnabled = false;
                BCloseEnabled = true;

                BLogStartEnabled = (!IsMituEnabled && selectedSerialPort.IsOpen) ^ (selectedSerialPort.IsOpen && (selectedSerialPortMitu is not null && selectedSerialPortMitu.IsOpen));
            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
        }

        private void BtnPortClose_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (selectedSerialPort is null) { throw new Exception("Serial port is undefined"); }
                if (!selectedSerialPort.IsOpen) { throw new Exception("Serial Port is not Open!"); }

                selectedSerialPort.Close();

                BOpenEnabled = true;
                BCloseEnabled = false;
                BLogStartEnabled = false;
            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }

        }

        private void BtnPortMituOpen_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(PortMitu)) { throw new Exception("Selected Port is not valid!"); }

                selectedSerialPortMitu = new SerialPort(PortMitu)
                {
                    Parity = Parity.None,
                    DataBits = 8,
                    StopBits = StopBits.One,
                    BaudRate = 19200,
                    NewLine = lineSeparator,
                    DtrEnable = true
                };
                selectedSerialPortMitu.DataReceived += SerialPortMitu_DataReceived;

                selectedSerialPortMitu.Open();

                if (!selectedSerialPortMitu.IsOpen) { throw new Exception("Serial Port can't be opened!"); }

                BOpenEnabledMitu = false;
                BCloseEnabledMitu = true;

                BLogStartEnabled = selectedSerialPortMitu.IsOpen && (selectedSerialPort is not null && selectedSerialPort.IsOpen);
            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
        }

        private void BtnPortMituClose_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (selectedSerialPortMitu is null) { throw new Exception("Serial port is undefined"); }
                if (!selectedSerialPortMitu.IsOpen) { throw new Exception("Serial Port is not Open!"); }

                selectedSerialPortMitu.Close();

                BOpenEnabledMitu = true;
                BCloseEnabledMitu = false;
                BLogStartEnabled = false;
            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }

        }

        private void BtnSelectFile_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var sfd = new SaveFileDialog()
                {
                    Title = "Where to save the log file?",
                    Filter = "Comma separated file (*.csv)|*.csv | Text file (*.txt)|*.txt"
                };


                sfd.ShowDialog();

                SelectedLogFile = sfd.FileName;

            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }

        }

        private void BtnStartLoging_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (selectedSerialPort is null) { throw new Exception("Serial port is undefined"); }
                if (!selectedSerialPort.IsOpen) { throw new Exception("Serial Port is not Open!"); }

                if (IsMituEnabled)
                {
                    if (selectedSerialPortMitu is null) { throw new Exception("Mitutoyo Serial port is undefined"); }
                    if (!selectedSerialPortMitu.IsOpen) { throw new Exception("Mitutoyo Serial Port is not Open!"); }
                }

                var qResult = MessageBoxResult.No;

                if (string.IsNullOrWhiteSpace(SelectedLogFile) && IsLogEnabled)
                {
                    qResult = MessageBox.Show("Log file is not defined! Continue?", "Warning!", MessageBoxButton.YesNo);

                    if (qResult == MessageBoxResult.No) return;
                }

                if (!string.IsNullOrWhiteSpace(SelectedLogFile) && IsLogEnabled)
                {

                    if (File.Exists(SelectedLogFile))
                    {
                        var responds = MessageBox.Show("File is exist, the contents will be replaced when you start the logging!", "Warning!", MessageBoxButton.YesNo);

                        if (responds == MessageBoxResult.No) return;
                    }

                    logWriter = new StreamWriter(SelectedLogFile, false);
                    logWriter.WriteLine("Time Stamp, Force, Displacement");
                }

                startLLogging = DateTime.Now;

                readTimer = new Timer(
                    new TimerCallback((object? o) => 
                    {
                        LoggingElapsed = DateTime.Now - startLLogging;

                        if (IsMituEnabled && selectedSerialPortMitu is not null && selectedSerialPortMitu.IsOpen && !PortMituLock.IsHeld)
                        {
                            selectedSerialPortMitu.WriteLine(ReadCommand);
                        }

                        if (PortImadaLock.IsHeld) return;
                        
                        selectedSerialPort.WriteLine(ReadCommand);
                    }), 
                    null, 
                    0, 
                    SelectedPeriod
                );

                ReceivedText.Clear();

                BLogStartEnabled = false;
                BLogStopEnabled = true;
            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
        }
        private void BtnStopLoging_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                BLogStartEnabled = true;
                BLogStopEnabled = false;

                if (readTimer is null) { throw new Exception("Timer is not defined"); }
                
                readTimer.Dispose();
                readTimer = null;

                if (logWriter == null) return;

                logWriter.Flush();
                logWriter.Close();
                logWriter = null;

            }

            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ERROR");
            }
        }
    }
}