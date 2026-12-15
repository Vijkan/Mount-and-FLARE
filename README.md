# Mount-and-FLARE
Mount and Blade Bannerlord with FLARE 
How to run 
1. Download a model and run it on llama.cpp
   
  1.2. go to [https://github.com/ggml-org/llama.cpp/releases]([url](https://github.com/ggml-org/llama.cpp/releases)) and download the windows x64 vulkan version
  
   1.3. once you work your way through installing it go to huggin face sign up for an account and do their little I promise not to do evil prompt then run the following in your terminal : llama serve -hf llmfan46/Qwen3.6-35B-A3B-uncensored-heretic-GGUF:Q3_K_M
   [incase you run into issues ]([url](https://huggingface.co/llmfan46/Qwen3.6-35B-A3B-uncensored-heretic-GGUF/blob/main/Qwen3.6-35B-A3B-uncensored-heretic-Q3_K_M.gguf))
   
   1.4. once you run that command or download the gguf manually from hugginface run this command in llama.cpp\build\bin\Release
   
    .\llama-server -m "Absolute path to your gguf" --tensor-split 1,0,0 --n-gpu-layers 999 --host 0.0.0.0 --port 8080 -c 16384 --jinja -rea off
    
   If you get any errors heres what each thing does
   
   tensor split makes sure your on your gpu not cpu so if it crashes or something run vulkaninfo --summary which lists out what each so whichever vulkan device your gpu is keep that on 1 or if its stil too big do something like 0.8,0.2,0
   
   <img width="3437" height="1382" alt="image" src="https://github.com/user-attachments/assets/2583bb27-53be-410a-ab5a-09b828931c46" />


--n-gpu-layers 999 makes sure the model doesn't run into system ram because we need that ram for bannerlord 

-c 16384  is the context length if you get errors you might need to decrease your context length  

--jinja -rea off turns off qwen 3's thinking where it shows you its thought process because thats breaking our immersion 

2. Build and install
Needs the .NET SDK (6 or newer) — https://dotnet.microsoft.com/download

cd LocalAIChat
dotnet build -c Release
If Bannerlord isn't in the default Steam folder:

dotnet build -c Release /p:GameFolder="D:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
The build copies everything into <Bannerlord>\Modules\LocalAIChat\. Enable Local AI Chat in the launcher's Mods tab and start a campaign.
