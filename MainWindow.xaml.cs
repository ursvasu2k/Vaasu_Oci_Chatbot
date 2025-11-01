using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using UglyToad.PdfPig;
namespace Vaasu_Oci_Chatbot
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    /// 
    
    public partial class MainWindow : Window
    {
        // Configuration - read from environment variables; do NOT hardcode secrets in source
        private static readonly string tenancyOcid = Environment.GetEnvironmentVariable("OCI_TENANCY_OCID") ?? "";
        private static readonly string userOcid = Environment.GetEnvironmentVariable("OCI_USER_OCID") ?? "";
        private static readonly string fingerprint = Environment.GetEnvironmentVariable("OCI_FINGERPRINT") ?? "";
        private static readonly string privateKeyPath = Environment.GetEnvironmentVariable("OCI_PRIVATE_KEY_PATH")
            ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".oci", "private.pem");
        private static readonly string region = Environment.GetEnvironmentVariable("OCI_REGION") ?? "us-ashburn-1";
        private static readonly string compartmentId = Environment.GetEnvironmentVariable("OCI_COMPARTMENT_OCID") ?? "";

        // API endpoint
        private static readonly string apiHost = $"inference.generativeai.{region}.oci.oraclecloud.com";
        private static readonly string apiPath = "/20231130/actions/chat";
        private static readonly HttpMethod method = HttpMethod.Post;
        private static readonly string url = $"https://{apiHost}{apiPath}";

        // Atlassian (for Jira/Confluence—update!)
      

        // API endpoint

        private List<ChatMessage> messages = new();
        private class DoubleToDecimalJsonConverter : JsonConverter<double>
        {
            public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                return reader.GetDouble();
            }

            public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
            {
                string formatted = value.ToString("F1", CultureInfo.InvariantCulture);
                decimal decValue = decimal.Parse(formatted, CultureInfo.InvariantCulture);
                writer.WriteNumberValue(decValue);
            }
        }
        public MainWindow()
        {
            InitializeComponent();
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Start with a welcome and initial "Hello"
            AddChatMessage("🤖 AI Buddy", "Hey! I'm your OCI chat helper. Ask about Jira, Confluence, PDFs, or links. Type below!");
            SendInitialHello();
        }
     
        private async void SendInitialHello()
        {
            string initialMessage = "Hello";
            AddMessage("You", initialMessage, Brushes.Yellow);
            messages.Add(new ChatMessage { role = "USER", content = new List<ContentItem> { new ContentItem { type = "TEXT", text = initialMessage } } });
            await SendChatRequest();
        }
        private async Task SendChatRequest()
        {
            try
            {
                AddMessage("🤖 AI Buddy", "Thinking...", Brushes.Gray);  // Loading

                // Fetch contexts (Jira/Confluence + PDF/Link)
                string userQuery = messages.Last().content[0].text;
                string enterpriseContext = await HelperExtClass.FetchEnterpriseContext(userQuery);
                string pdfLinkContext = await HelperExtClass.FetchPdfOrLinkContext(userQuery);
                string fullContext = enterpriseContext + " " + pdfLinkContext;

                // Build request body (same as before)
                var chatRequestObj = new
                {
                    apiFormat = "GENERIC",
                    messages = messages.Select(m => new
                    {
                        role = m.role,
                        content = m.content.Select(c => new { type = c.type, text = c.text }).ToArray()
                    }).ToArray(),
                    maxTokens = 2048,
                    temperature = 1.0,
                    frequencyPenalty = 0.0,
                    presencePenalty = 0.0,
                    topP = 1.0,
                    topK = 0,
                    isStream = false
                };

                var bodyObject = new
                {
                    compartmentId,
                    servingMode = new { servingType = "ON_DEMAND", modelId = "ocid1.generativeaimodel.oc1.iad.amaaaaaask7dceyaa6g75r2qqmtzjaooqtlxv4lxkpcqp2jdd6plpq7yq7ea" },
                    chatRequest = chatRequestObj
                };

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = false,
                    Converters = { new DoubleToDecimalJsonConverter() }
                };

                // Add system prompt with context
                messages.Insert(0, new ChatMessage
                {
                    role = "SYSTEM",
                    content = new List<ContentItem> { new ContentItem { type = "TEXT", text = $"You are a helpful work assistant. Use this fresh data: {fullContext}. Answer clearly and always cite sources, like [From Jira] or [PDF page 2]. If unsure, say so." } }
                });

                string body = JsonSerializer.Serialize(bodyObject, jsonOptions);
                byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                int contentLength = bodyBytes.Length;

                string date = DateTime.UtcNow.ToString("r");
                using SHA256 sha256 = SHA256.Create();
                byte[] hashBytes = sha256.ComputeHash(bodyBytes);
                string contentSha256 = Convert.ToBase64String(hashBytes);

                string signingString = $"(request-target): {method.Method.ToLower()} {apiPath}\n" +
                                       $"host: {apiHost}\n" +
                                       $"date: {date}\n" +
                                       $"content-length: {contentLength}\n" +
                                       $"content-type: application/json\n" +
                                       $"x-content-sha256: {contentSha256}";

                string signature = SignWithDotNet(signingString, privateKeyPath);
                if (string.IsNullOrEmpty(signature)) throw new Exception("Signing failed!");

                string authHeaderParams = $"version=\"1\"," +
                                          $"headers=\"(request-target) host date content-length content-type x-content-sha256\"," +
                                          $"keyId=\"{tenancyOcid}/{userOcid}/{fingerprint}\"," +
                                          $"algorithm=\"rsa-sha256\"," +
                                          $"signature=\"{signature}\"";

                using HttpClient client = new();
                using HttpRequestMessage request = new(method, url) { Content = new ByteArrayContent(bodyBytes) };

                request.Headers.Add("Date", date);
                request.Headers.Add("x-content-sha256", contentSha256);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                request.Content.Headers.ContentLength = contentLength;
                request.Headers.Authorization = new AuthenticationHeaderValue("Signature", authHeaderParams);

                HttpResponseMessage response = await client.SendAsync(request);
                string responseContent = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode) throw new Exception($"API Error: {response.StatusCode} - {responseContent}");

                // Parse response (same as before)
                var apiResponse = JsonSerializer.Deserialize<ApiChatResponse>(responseContent, jsonOptions);
                if (apiResponse?.chatResponse?.choices?.Count > 0 && apiResponse.chatResponse.choices[0].message?.content?.Count > 0)
                {
                    string responseText = apiResponse.chatResponse.choices[0].message.content[0].text;

                    // Remove loading, add real reply
                    ChatPanel.Children.RemoveAt(ChatPanel.Children.Count - 1);
                    // AddMessage("🤖 AI Buddy", responseText, Brushes.Magenta);
                    AddChatMessage("🤖 AI Buddy", responseText);

                    // Add to history
                    messages.Add(new ChatMessage { role = "ASSISTANT", content = new List<ContentItem> { new ContentItem { type = "TEXT", text = responseText } } });

                    // Remove system prompt for next turn
                    messages.RemoveAt(0);
                }
                else throw new Exception("Bad response structure");
            }
            catch (Exception ex)
            {
                ChatPanel.Children.RemoveAt(ChatPanel.Children.Count - 1);  // Remove loading
                AddMessage("🤖 AI Buddy", $"Oops: {ex.Message}. Try again?", Brushes.Red);
            }
        }
        private static string SignWithDotNet(string signingString, string keyPath)
        {
            try
            {
                if (!File.Exists(keyPath))
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"Private key not found: {keyPath}");
                    Console.ResetColor();
                    return null;
                }

                string privateKeyPem = File.ReadAllText(keyPath);

                // Detect key format
                bool isPkcs1 = privateKeyPem.Contains("BEGIN RSA PRIVATE KEY");
                bool isPkcs8 = privateKeyPem.Contains("BEGIN PRIVATE KEY");

                if (!isPkcs1 && !isPkcs8)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("Unsupported private key format.");
                    Console.ResetColor();
                    return null;
                }

                Console.ForegroundColor = ConsoleColor.Gray;
                Console.WriteLine($"Key format: {(isPkcs1 ? "PKCS#1" : "PKCS#8")}");
                Console.ResetColor();

                // Extract base64 content
                string[] lines = privateKeyPem.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                StringBuilder base64KeyBuilder = new();
                bool insideKey = false;

                foreach (string line in lines)
                {
                    if (line.StartsWith("-----BEGIN"))
                    {
                        insideKey = true;
                        continue;
                    }
                    if (line.StartsWith("-----END"))
                    {
                        break;
                    }
                    if (insideKey)
                    {
                        base64KeyBuilder.Append(line.Trim());
                    }
                }

                string base64Key = base64KeyBuilder.ToString();
                byte[] privateKeyBytes = Convert.FromBase64String(base64Key);

                // Import key
                using RSA rsa = RSA.Create();

                int bytesRead;
                if (isPkcs1)
                {
                    rsa.ImportRSAPrivateKey(privateKeyBytes, out bytesRead);
                }
                else if (isPkcs8)
                {
                    rsa.ImportPkcs8PrivateKey(privateKeyBytes, out bytesRead);
                }
                else
                {
                    return null;
                }

                // Sign the string
                byte[] signingBytes = Encoding.UTF8.GetBytes(signingString);
                byte[] signatureBytes = rsa.SignData(signingBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                return Convert.ToBase64String(signatureBytes);
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"Signing exception: {ex.Message}");
                Console.ResetColor();
                return null;
            }
        }

        private async void SendButton_Click(object sender, RoutedEventArgs e)
        {
            string userInput = InputBox.Text.Trim();
            if (string.IsNullOrEmpty(userInput)) return;

            AddMessage("You", userInput, Brushes.Yellow);
            InputBox.Clear();

            messages.Add(new ChatMessage { role = "USER", content = new List<ContentItem> { new ContentItem { type = "TEXT", text = userInput } } });
            await SendChatRequest();

            InputBox.Focus();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
        }

        private void InputBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter && !e.IsRepeat)
            {
                SendButton_Click(null, null);
            }
        }

        private void AddMessage(string sender, string text, Brush color)
        {
            var messageBlock = new TextBlock
            {
                Text = $"{sender}: {text}",
                Foreground = color,
                Margin = new Thickness(0, 5, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };

            ChatPanel.Children.Add(messageBlock);
            ChatPanel.ScrollToEnd();  // Custom extension below
        }
        private void AddChatMessage1(string sender, string text)
        {
            var textBlock = new TextBlock
            {
                Text = $"{sender}: {text}",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0),
            };

            // Apply style based on sender
            if (sender == "User")
                textBlock.Style = (Style)FindResource("UserMessageStyle");
            else
                textBlock.Style = (Style)FindResource("AiMessageStyle");

            ChatPanel.Children.Add(textBlock);
            ChatPanel.ScrollToEnd();
        }

        private void AddChatMessage0(string sender, string message)
        {
            var border = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Margin = new Thickness(sender == "User" ? 80 : 20, 6, sender == "User" ? 20 : 80, 6),
                Background = (sender == "User")
                    ? new SolidColorBrush(Color.FromRgb(36, 36, 36))    // dark gray for user
                    : new SolidColorBrush(Color.FromRgb(22, 28, 35))    // blueish dark tone for AI
            };

            var textBlock = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 18,
                Foreground = (sender == "User")
                    ? new SolidColorBrush(Color.FromRgb(212, 175, 55))  // gold
                    : new SolidColorBrush(Color.FromRgb(0, 184, 217))   // cyan-blue
            };

            border.Child = textBlock;
            ChatPanel.Children.Add(border);
            ChatPanel.ScrollToEnd();
        }
        private void AddChatMessage(string sender, string message)
        {
            // Example for adding AI message in MainWindow.xaml.cs
            var aiMessageBorder = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(17, 17, 17)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Margin = new Thickness(10, 5, 60, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 12,
                    Color = (Color)ColorConverter.ConvertFromString("#E0F7FA"),
                    Opacity = 0.4,
                    ShadowDepth = 0
                }
            };

            // Add the glassy glow effect here 👇
            aiMessageBorder.Effect = new DropShadowEffect
            {
                BlurRadius = 12,
                Color = (Color)ColorConverter.ConvertFromString("#E0F7FA"),
                Opacity = 0.4,
                ShadowDepth = 0
            };

            var aiText = new TextBox
            {
                Text = message, // your AI reply
                Style = (Style)this.FindResource("AiMessageStyle")
            };

            aiMessageBorder.Child = aiText;
            ChatPanel.Children.Add(aiMessageBorder);

            ChatPanel.ScrollToEnd();
        }


        // Chat message structure
        public class ChatMessage
        {
            [JsonPropertyName("role")]
            public string role { get; set; }
            [JsonPropertyName("content")]
            public List<ContentItem> content { get; set; } = new();
        }

        public class ContentItem
        {
            [JsonPropertyName("type")]
            public string type { get; set; }
            [JsonPropertyName("text")]
            public string text { get; set; }
        }

        // Updated response structure to match actual API (chatResponse wraps choices)
        public class ApiChatResponse
        {
            [JsonPropertyName("chatResponse")]
            public ChatResponse chatResponse { get; set; }
        }

        public class ChatResponse
        {
            [JsonPropertyName("apiFormat")]
            public string apiFormat { get; set; }
            [JsonPropertyName("choices")]
            public List<Choice> choices { get; set; } = new();
        }

        public class Choice
        {
            [JsonPropertyName("index")]
            public int index { get; set; }
            [JsonPropertyName("message")]
            public ChatMessage message { get; set; }
        }

        // New MCP Fetcher: Grabs from PDF (local or URL) or Weblink
        
    }

    public static class HelperExtClass
    {

        //public static readonly string AtlassianBaseUrl = "https://yourcompany.atlassian.net";
        public static readonly string AtlassianBaseUrl = Environment.GetEnvironmentVariable("ATLASSIAN_BASE_URL") ?? "https://yourcompany.atlassian.net";
        public static readonly string JiraApiToken = Environment.GetEnvironmentVariable("JIRA_API_TOKEN") ?? "";  // Provide via environment variable

        // In FetchEnterpriseContext (or wherever you set headers):
        
        public static readonly string ConfluenceApiToken = Environment.GetEnvironmentVariable("CONFLUENCE_API_TOKEN") ?? "";
        public static void ScrollToEnd(this UIElement element)
        {
            if (element is ScrollViewer sv)
                sv.ScrollToEnd();
        }
        // MCP Fetcher: Grabs Jira ticket + related Confluence pages
        public static async Task<string> FetchEnterpriseContext(string query)
        {
            string context = "";
            using HttpClient client = new();
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", JiraApiToken);  // Same for Confluence

            // Step 1: Fetch Jira ticket (e.g., extract key like "FPS-98777" from query) //kovaa
            string jiraKey = ExtractJiraKey(query);  // Simple regex: e.g., "FPPRT-\d+"
            if (!string.IsNullOrEmpty(jiraKey))
            {
                string jiraUrl = $"{AtlassianBaseUrl}/rest/api/2/issue/{jiraKey}?fields=status,summary,description";
                string jiraResponse = await client.GetStringAsync(jiraUrl);
                dynamic jiraJson = JsonSerializer.Deserialize<object>(jiraResponse);
                context += $"Jira {jiraKey}: Status={jiraJson.fields.status.name}, Summary={jiraJson.fields.summary}. ";
            }

            // Step 2: Search Confluence for related pages (using CQL: text matches query)
            string confUrl = string.Empty; //$"{AtlassianBaseUrl}/wiki/rest/api/search?cql=text ~ '{query}' AND type=page&limit=3&expand=body.storage";  // CQL search //kovaa
            if (!string.IsNullOrEmpty(confUrl))
            {
                string confResponse = await client.GetStringAsync(confUrl);
                dynamic confJson = JsonSerializer.Deserialize<object>(confResponse);
                foreach (var result in confJson.results)
                {
                    //kovaa
                    //context += $"Confluence Page: {result.title} - Snippet: {result.body.storage.value.Substring(0, 200)}... [Link: {result._links.base + result._links.webui}]. ";
                    context += $"Confluence Page: {result.title} - Snippet: {result.body.storage.value.Substring(0, 200)}... [Link: {result._links["base"] + result._links.webui}]. ";

                }
            }
            return context.Length > 0 ? $"Work Data: {context}" : "No matching Jira/Confluence found.";
        }

        // Helper: Pull Jira key from query (e.g., "status of JIRA FPPRT-12345")
        private static string ExtractJiraKey(string query)
        {
            // Simple: Look for "JIRA XXXX-#####"
            var match = System.Text.RegularExpressions.Regex.Match(query, @"(?i)\b([a-z]+-\d+)\b");
            return match.Success ? match.Groups[1].Value : "";
        }


        // New MCP Fetcher: Grabs from PDF (local or URL) or Weblink
        public static async Task<string> FetchPdfOrLinkContext(string query)
        {
            string context = "";
            using HttpClient client = new();

            // Check if query has "PDF:" or "LINK:" prefix (e.g., user says "PDF: C:\report.pdf" or "LINK: https://...")
            if (query.ToUpper().StartsWith("PDF:"))
            {
                string pdfPathOrUrl = query.Substring(4).Trim();  // Extract path/URL after "PDF:"
                string pdfContent = await GetPdfText(pdfPathOrUrl);  // Fetch/extract text
                if (!string.IsNullOrEmpty(pdfContent))
                {
                    // Simple "ingest": Search for relevant bits (e.g., keywords from query)
                    string relevantSnippet = ExtractRelevantFromText(pdfContent, query);  // Custom helper below
                    context += $"PDF Snippet: {relevantSnippet}. ";
                }
            }
            else if (query.ToUpper().StartsWith("LINK:"))
            {
                string linkUrl = query.Substring(5).Trim();  // Extract URL after "LINK:"
                string linkContent = await GetWebpageText(linkUrl, client);  // Scrape text
                if (!string.IsNullOrEmpty(linkContent))
                {
                    string relevantSnippet = ExtractRelevantFromText(linkContent, query);
                    context += $"Link Snippet: {relevantSnippet} [Source: {linkUrl}]. ";
                }
            }

            return context.Length > 0 ? $"Extra Data: {context}" : "No PDF/link info found.";
        }

        // Helper: Download and extract text from PDF (local file or URL)
        private static async Task<string> GetPdfText(string pathOrUrl)
        {
            try
            {
                byte[] pdfBytes;
                if (pathOrUrl.StartsWith("http"))  // It's a URL—download
                {
                    using HttpClient client = new();
                    pdfBytes = await client.GetByteArrayAsync(pathOrUrl);
                }
                else  // Local file
                {
                    pdfBytes = await File.ReadAllBytesAsync(pathOrUrl);
                }

                // Use iTextSharp or PdfPig (add NuGet: Install-Package PdfPig) to extract text
                using var document = PdfDocument.Open(pdfBytes);
                string fullText = "";
                foreach (var page in document.GetPages())
                {
                    fullText += page.Text + "\n";  // Simple concat—limit to first 5 pages if huge
                    if (page.Number > 5) break;
                }
                return fullText.Trim();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PDF fetch error: {ex.Message}");  // Friendly log
                return "";
            }
        }

        // Helper: Scrape text from webpage (basic—use AngleSharp NuGet for better: Install-Package AngleSharp)
        private static async Task<string> GetWebpageText(string url, HttpClient client)
        {
            try
            {
                string html = await client.GetStringAsync(url);
                // Simple strip tags (or use AngleSharp: var doc = new Document(html); return doc.Body.TextContent;)
                return System.Text.RegularExpressions.Regex.Replace(html, "<.*?>", " ").Trim();  // Rough text extract
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Link fetch error: {ex.Message}");
                return "";
            }
        }

        // Helper: Pull "relevant" bits from text (search for query keywords)
        private static string ExtractRelevantFromText(string fullText, string query)
        {
            // Basic: Find sentences with query words (improve with regex or embeddings later)
            string[] sentences = fullText.Split(new[] { '.', '!', '?' }, StringSplitOptions.RemoveEmptyEntries);
            var matches = sentences.Where(s => s.ToLower().Contains(query.ToLower())).Take(3).ToArray();
            return string.Join(" ", matches).Substring(0, 500);  // Limit to 500 chars
        }
        // MCP Fetcher: Grabs Jira ticket + related Confluence pages
       
        // Helper: Pull Jira key from query (e.g., "status of JIRA FPPRT-12345")
       

    }
}
