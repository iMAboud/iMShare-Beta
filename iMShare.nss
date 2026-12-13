item(type='file|dir|drive|namespace' mode="multiple" title='Upload' cmd='@app.dir\plugins\imshare\iMShare.exe' args='--upload "@sel.path"' image=\uE214)

item(type='dir|drive' title='Download Here' cmd='@app.dir\plugins\imshare\iMShare.exe' args='--download "@sel.path"' image=\uE213)

item(type='back' title='Download' cmd='@app.dir\plugins\imshare\iMShare.exe' args='--download "@sel.dir"' image=\uE213)
