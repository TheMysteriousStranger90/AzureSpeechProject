# AzioSpeech

## AzioSpeech Recognition and Translation

A desktop application built with Avalonia UI that provides real-time speech recognition and translation using Azure Speech Services. Convert spoken words into text and translate them into multiple languages with professional-grade accuracy.

![Image 1](Screenshots/Screen1.png)
![Image 2](Screenshots/Screen2.png)
![Image 3](Screenshots/Screen3.png)
![Image 4](Screenshots/Screen4.png)
![Image 5](Screenshots/Screen5.png)
![Image 6](Screenshots/Screen6.png)
![Image 7](Screenshots/Screen7.png)

## Features

**Real-time Speech Recognition**
- High-quality speech-to-text conversion
- Support for multiple audio formats and sample rates

**Multi-language Translation**
- Real-time translation to 9+ languages
- Support for Russian, Spanish, French, German, Italian, Portuguese, Japanese, Korean, and Chinese.
- Side-by-side original and translated text display

**Flexible Export Options**
- Save transcripts in multiple formats (TXT, JSON, SRT)
- Automatic timestamping for all segments
- Organized file management with custom output directories

**Secure Credential Management**
- Encrypted storage of Azure Speech Service keys

⚙**Advanced Audio Configuration**
- Customizable sample rates (8kHz to 48kHz)
- Bit depth options (8-bit to 32-bit)
- Mono/stereo channel selection
- Optimized for Azure Speech Services (16kHz, 16-bit, mono recommended)

## Prerequisites

### Azure Account Setup

1. **Create an Azure Account**
    - Visit [Azure Portal](https://portal.azure.com)
    - Sign up for a free account or use your existing subscription

2. **Create a Speech Service Resource**
    - Use the Azure Portal:
    - Navigate to "Create a resource"
    - Search for "Speech" and select "Speech Services"
    - Fill in the required information:
     - **Subscription**: Your Azure subscription
     - **Resource Group**: Create new or select existing
     - **Region**: Choose your preferred region (e.g., East US, West Europe)
     - **Name**: Unique name for your service
     - **Pricing tier**: Select appropriate tier (F0 for free tier, S0 for standard)

3. **Get Your Credentials**
    - After deployment, go to your Speech Service resource
    - Navigate to "Keys and Endpoint"
    - Copy one of the keys and the region
    - You'll need these for the application configuration

### System Requirements

- **Operating System**: Windows 11
- **.NET Runtime**: .NET 9.0
- **Microphone**: Any compatible audio input device
- **Internet Connection**: Required for Azure Speech Services

## Configuration

### Initial Setup

1. **Launch the Application**
    - Open the application
    - Navigate to the "Settings" tab

2. **Configure Azure Speech Service**
    - **Region**: Enter your Azure Speech Service region (e.g., `eastus`, `westeurope`)
    - **Key**: Enter your Azure Speech Service key
    - Use the Show/Hide button to verify your key entry

3. **Audio Settings** (Optional)
    - **Microphone**: "Windows default input device" (follows Settings → System → Sound → Input) or a specific capture device. If the chosen device is unplugged, recording falls back to the Windows default.
    - **Keep microphone ready**: *Automatic* (default) keeps Bluetooth microphones open between recordings, because Bluetooth headsets need a few seconds to start sending audio and the first words of a recording would otherwise be lost; *Always* does it for any microphone; *Never* opens the microphone only while recording. A microphone kept ready makes Windows show it as in use; audio outside a recording is discarded and never sent or saved. During a recording, start speaking when the dot in the recording overlay turns red.
    - **Sample Rate**: 16000 Hz (recommended) or 8000 Hz
    - **Bits Per Sample**: 16 bits
    - **Channels**: 1 (mono)

4. **Output Directory**
    - Click "Browse..." to select where transcripts will be saved
    - Default: `Documents\AzioSpeechRecognitionAndTranslation\Transcripts`

5. **Save Settings**
    - Click "Save Settings" to store your configuration

### Advanced Configuration

#### Audio Quality Settings
Azure Speech audio streams accept only 16-bit mono PCM at 8 kHz or 16 kHz, so the Settings tab offers just those
formats. 16 kHz gives the best recognition quality. Unsupported values from older versions are reset to 16 kHz,
16-bit, mono when the settings are loaded.

#### Files and Locations
| What | Where |
|------|-------|
| Settings (Azure key encrypted with Windows DPAPI) | `%APPDATA%\AzureSpeechProject\settings.json` |
| Application logs (one file per day) | `%LOCALAPPDATA%\AzioSpeech\Logs\azure_speech_yyyyMMdd.log` |
| Crash reports | `%LOCALAPPDATA%\AzioSpeech\Logs\crash_*.log` |
| Transcripts (default, configurable) | `Documents\AzioSpeechRecognitionAndTranslation\Transcripts` |

Logs never contain the Azure key or the recognized text.

#### Supported Languages
- **Speech Recognition**: English (en-US)
- **Translation Targets**: Russian (ru), Spanish (es), French (fr), German (de), Italian (it), Portuguese (pt), Japanese (ja), Korean (ko), Chinese Simplified (zh-Hans)

## Usage

### Basic Transcription

1. **Start Recording**
    - Click the "Start Recording" button
    - Grant microphone permissions if prompted
    - Speak clearly into your microphone

2. **Monitor Progress**
    - Real-time transcription appears in the left panel
    - Status bar shows recording progress

3. **Stop Recording**
    - Click "Stop Recording" when finished
    - Review the transcription results

4. **Save Results**
    - Click "Save" to export your transcript
    - Choose from TXT, JSON, or SRT formats

### Translation Workflow

1. **Enable Translation**
    - Check "Enable Translation" in the control panel
    - Select your target language from the dropdown

2. **Start Recording**
    - Begin recording as normal
    - Translation appears in real-time in the right panel

3. **Export Results**
    - Save both original and translated versions
    - Files are automatically named with language suffixes

## Troubleshooting

### Common Issues

**Authentication Errors**
- Verify your Azure Speech Service key and region
- Ensure your Azure subscription is active
- Check that your Speech Service resource is properly configured

**Audio Issues**
- Confirm microphone permissions are granted
- Test microphone functionality in system settings
- Try different audio quality settings

**Network Connectivity**
- Ensure stable internet connection
- Check firewall settings for outbound HTTPS traffic
- Verify Azure service availability in your region

## Contributing

Contributions are welcome. Please fork the repository and create a pull request with your changes.

## Author

Bohdan Harabadzhyu (Bogdan Garabagiu)

## License

[MIT](https://choosealicense.com/licenses/mit/)

*This application is not affiliated with Microsoft Corporation. Azure and Azure Speech Services are registered trademarks of Microsoft Corporation.*

## Microsoft Store

[![Get it from Microsoft Store](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9PFV5DG73198)

## SourceForge

[![Download AzureSpeechProject](https://a.fsdn.com/con/app/sf-download-button)](https://sourceforge.net/projects/azurespeechproject/files/latest/download)

## Article on Habr

A detailed walkthrough of how this application is built (in Russian):
[Голос в текст, текст в перевод: строим десктопное приложение для распознавания речи с Azure Speech SDK и NAudio](https://habr.com/ru/articles/1034136/)

## YouTube Review
<details>
<summary>📺 Watch Video Review</summary>

[![YouTube](https://img.youtube.com/vi/m6Bu3btp9uw/maxresdefault.jpg)](https://youtu.be/m6Bu3btp9uw)
</details>
