// What is new in each version. The newest is on top, and the notes match CHANGELOG.md word for word.
const RELEASE_NOTES = [
  ['1.1.682', [
    'Alerts in Discord are laid out like the honeypot warning: the title, one sentence with how it ended in bold, and a small square icon at the right. The big picture and the lists are gone, and the rest is in small print.',
    'Each alert has an Open in Rabbid Lab button that opens the page it is about, such as Sensors or Alerts. It uses a name you added under Settings > Console address, or else the name of the computer.',
  ]],
  ['1.1.681', [
    'Groups: Add members only adds and Remove members only removes, each in its own window. You tick at the left, and the right lists who will be added or removed.',
    'View members shows who is in a group, and View groups what somebody is in. Move or add members to other groups from there. The number in the Members column opens it too.',
    'Paste a list of names, logon names or email addresses to tick them all at once, or copy the members of another group.',
    'If Active Directory refuses one member, the others are still added, and the message says who was refused and why.',
    'Adding somebody to a privileged group asks you to confirm.',
  ]],
  ['1.1.680', [
    'Active Directory: Add members and Add to groups open a window with your OUs and what is in them. Tick an OU to select everything in it, then untick anybody you do not want.',
    'Move, New user, the default OUs and every other Browse button use the same window to select an OU. New OU creates one there.',
    'The Create users, groups and computers permission now also allows creating OUs, within the same scope as before.',
    'Tick users, then groups: the ticks stay when you go to another list, and a strip under the list adds them to those groups or removes them.',
    'Right-click a row in any list with tick boxes for its Actions menu. On a ticked row it applies to everything that is ticked. Clear, beside the number of selected rows, unticks them all.',
    'New and Actions are side by side above every list, in the same grey.',
  ]],
  ['1.1.679', [
    'Alerts in Discord, Slack and Teams have their own pictures: Critical, Warning, Info, a computer that is offline and one that is back online. Only sensor alerts show the sensor pictures now.',
    'Info alerts show a picture. They asked for one that was not there.',
    'Watched programs: when only the command line matched, the alert says that a command matched the program. It said that the program itself was started.']],
  ['1.1.678', [
    'New user, Offboard and running a job on a user: choose Now, a time that fits such as Monday at 8:00 AM, or pick a date and time. Install software and Reimage computers have the same list.',
    'Dates open a calendar that looks like the rest of the app, and times are a list of half hours. It is the same box everywhere: jobs, roles, account expiration, the Activity report and date fields on devices.']],
  ['1.1.677', [
    'The client no longer climbs to over 1 GB of memory on computers that have been on for days.',
    'Watched programs are seen about a second after they start. On those computers Windows announced them late, so they were also blocked late. The client has a new version for this, 1.1.677.']],
  ['1.1.676', [
    'Task Manager shows the client and its guard by their own names, Rabbid Lab Client and Rabbid Lab Client Guard. Both had the same name before. The client has a new version for this, 1.1.676.',
    'Deploy the client: the GPO also lets the guard past Defender attack surface reduction rules. If you deploy with Group Policy, select Deploy again. The Intune path is now two paths.']],
  ['1.1.675', [
    'New page: Activity, under Overview. Jobs, sign-ins, changes, sensors and computers are in one list that you can filter and group by user, type, target or status. It replaces the Queue and the Activity log in Settings. Old links open it.',
    'A failed job shows its error, Retry and Mark as resolved in the side panel, not in the list.',
    'Names are capitalized everywhere, such as Anthony. You sign in the same way as before.',
    'Jobs set for a time the clocks skip run at the right time in time zones that change by 30 minutes or two hours.',
  ]],
  ['1.1.674', [
    'Uninstalling the client unblocks the programs and the network it had blocked. They stayed blocked before. The client has a new version for this, 1.1.674.',
    'The wiki has 18 new articles, such as Printers, Setups, Sync, Alerts, Capture an image and Sign in with Microsoft 365 or Google.',
    'Wiki: links in lists are white and underlined, like every other link. They were purple.',
    'Group Policy: the help text of the check-in setting says 5 minutes, as the client does.',
  ]],
  ['1.1.673', [
    'The script that removes the client without its server also unblocks the programs the client had blocked, and removes the rollback task and the kept copy of the client from before the last update.',
    'Your picture: the see-through parts of a PNG stay see-through. Before, they turned black.',
    'A computer that was off for the whole day a job waited for it shows as Was off in Run history, as it does in Queue. It showed as Expired.',
    'Links and Sensors: without the right to add, the bar at the top has no purple button.',
  ]],
  ['1.1.672', [
    'Actions menus: the arrow keys work as soon as a menu opens.',
    'Links: the bar at the top shows which view is selected.',
    'Overview, What needs you: Approve stays busy until the list is up to date again. The quote of the day changes at midnight during daylight saving time too.',
    'Copy works on registry paths and on the Microsoft cloud script when the console is opened over http.',
    'Wiki: search finds phrases that run over two lines, and the steps for deploying the client with your own GPO are complete.',
  ]],
  ['1.1.671', [
    'Jobs: a job set for a time between 2:00 and 3:00 AM now runs on the night the clocks go forward. Before, a job set to run once at that time never ran.',
    'Jobs: a monthly job with a day such as 05, saved through the API, is refused. Before, it was saved and never ran.',
    'Docker: the image can be built again, and the Docker download has the license, the changelog and the script that removes the client.',
  ]],
  ['1.1.670', [
    'The wiki has been checked line by line against the app and corrected. It now covers the setup code for the first sign-in, HTTPS in Docker, how AD audit reads who made each change, and the menu as it is today.',
    'Wiki: device groups, device policies and working on a computer live have articles of their own.',
    'Devices, Drives: messages about Free up space, Check for errors and Eject now name the right tab, Run history.',
  ]],
  ['1.1.669', [
    'Find a setting finds every phrase on the Settings pages. Before, a few were missed.',
    'The page everything sits in is rewritten to our code rules. It looks and works as before.',
  ]],
  ['1.1.668', [
    'The console itself is rewritten to our code rules: the top bar, the sidebar, Settings, Devices, the side panel, toasts and the opening screen. It looks and works as before, except for the fixes below.',
    'Pages with a large list react faster to every change. Before, each change on Overview cost about 10 ms more.',
    'The Activity log always shows the result of the last search. Before, a slow earlier answer could replace it.',
    'The uninstall code of one computer no longer appears in the panel of another computer.',
    'Group Policy and Imaging no longer open by address for somebody who may not see them.',
    'Somebody without access to any of the main pages gets the Wiki. Before, the page was empty.',
    'Escape no longer closes the screen of a running update, and that screen no longer switches back to Downloading after the connection was lost.',
    'Settings that could not be saved go back to their earlier value and say why: automatic updates, the approval of new computers, idle time and lock-out.',
    'Copying works in a window when the console is opened over plain HTTP.',
    'A computer that is open in the side panel over another page stays up to date.',
    'When unlocking an account or ending a session fails, the reason stays on the page.',
    'Times read 1 hour ago instead of 1 hours ago, and yesterday evening is Yesterday instead of Today.',
  ]],
  ['1.1.667', [
    'The Windows client is rewritten to our code rules and has a new version, 1.1.667. It looks and works as before, except for the fixes below.',
    'A script that is stopped at its time limit counts as failed. Before, it could count as successful.',
    'Renaming a registry value to other capital letters keeps the value. Before, it was deleted.',
    'Deleting a folder no longer changes the files that a link inside the folder leads to.',
    'A client update whose download hangs is tried again. Before, the client could wait for it forever.',
    'A power cut no longer leaves the client without its identity or its list of watched programs.',
    'The client no longer loads a whole file into memory to see who signed it. For large installers that saves more than 100 MB.',
    'A file that another program has open is checked again later, and a blocked file stays blocked while it is open.',
    'A report that the server refuses no longer holds up the reports after it.',
    'Ask IT for help says clearly why a request was not sent.',
    'A result that is too large to send shows a message. Before, nothing came back.',
    'Processes shows the names of accounts again once the domain can be reached.',
  ]],
  ['1.1.666', [
    'Setup, the updater and the imaging tool are rewritten to our code rules. They look and work as before, except for the fixes below.',
    'An update that finds a file in use puts every earlier file back. Before, the server could be left with files from two versions.',
    'An update waits for a service that is slow to stop, and starts it again when the update fails.',
    'A download that fails or stalls keeps saying why. After a server restart in the middle of a download it starts again right away. Before, it could wait six hours.',
    'A quiet installation checks the port, the folder and the names before it changes anything.',
    'Cancel after Change in Setup brings back the earlier answers.',
    'Renewing the certificate never deletes a key that the new certificate uses.',
    'Removing Rabbid Lab with all data also removes downloaded updates, the license and the notice.',
    'Sending an image to the server stops with a clear message after ten minutes without an answer.',
    'Boot media has to be made again once, because the imaging tool on it changed.',
  ]],
  ['1.1.665', [
    'Lists, the filter bar, the picker windows and Ctrl+K search are rewritten to our code rules. They look and work as before, except for the fixes below.',
    'Opening all filters is about 13 times faster in a list with 1,000 rows, and 4 times with 5,000.',
    'Shift+click after sorting ticks the rows you see between the two clicks. Before, it could tick other rows.',
    'A live update no longer takes the keyboard away from the filter bar, the page buttons or the column headings.',
    'Enter and Space open and close a group in a list.',
    'Group by keeps working when the column it used is gone.',
    'Enter on Remove in the Advanced filter removes that condition.',
    'A column you move while the list updates lands where you drop it, and a list keeps its width while you resize a column.',
    'Typing in search asks Active Directory once, when you stop typing. Before, it asked up to seven times.',
    'Search asks Active Directory again after a search failed, and every time you open it.',
    'The highlighted search result stays the same when more results come in.',
  ]],
  ['1.1.664', [
    'Signing in, sessions, MFA and company sign-in are rewritten to our code rules, the page and the server. Signing in works as before, except for the fixes below.',
    'A job result from a computer can be up to 2 MB. One with a long script output went over the limit of 64 KB and was refused.',
    'Opening the sign-in page while you are signed in opens the console. Before, it said that the server could not be reached.',
    'The sign-in page works in a browser that blocks site storage. Before, it stayed empty.',
    'When a domain name and a local name both have to wait after incorrect passwords, the first button no longer stays stuck.',
    'The wait after an incorrect password reads Retry in 5 s, with the space that was missing.',
    'A domain controller you set back to Automatic stays on Automatic after you type a name with another domain and change it back.',
    'A half-typed domain can no longer become the domain that the box goes back to.',
    'Signing in and out keeps working when the sessions file cannot be written. The server tries to write it again later.',
    'The server no longer keeps small leftovers of ended sessions until it restarts.',
    'There is a setup code even when its file cannot be read.',
    'Choosing how accounts sign in no longer gives a server error when the list has an empty name.',
  ]],
  ['1.1.663', [
    'The code that starts the server is rewritten to our code rules, with the certificates, console addresses, updates, inventories and installs of new computers. It works as before, except for the fixes below.',
    'A certificate for added console addresses is no longer trusted on the server after it is replaced.',
    'Removing an address from the console list without choosing one is refused and no longer logged.',
    'A computer whose inventory or check-in has an empty entry is saved, and no longer gets a server error.',
    'Jobs, setups, sensors, alerts, watched programs, bots and Active Directory groups no longer give a server error when a list has an empty entry.',
    'A job result with an empty step is taken, and the job shows as failed.',
    'When the imaging tool stops without a readable reason, the console says that it stopped.',
    'Two people can no longer approve the same new computer, or add the same console address, at the same moment.',
    'The console address page works when the registry cannot be read.',
    'A crash while old activity of a computer is removed no longer leaves half a file.',
    'Help requests on Overview no longer read the whole activity log every 30 seconds for each person.',
  ]],
  ['1.1.662', [
    'The code of Overview, its dashboards and the built-in scripts is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'Unlock on Overview works again when an account is still locked after you press it.',
    'Times such as 7 min ago keep counting while Overview is open.',
    'Escape while you drag a part puts it back for good. It could still land somewhere else.',
    'A part that you take off and put back gets fresh data.',
    'Parts you point at on the shelf no longer stay empty, and a running job shows how many computers are done.',
    'The bars of the servers no longer start from zero at every update.',
    'Overview asks for less: no readings when every server is offline, and no jobs or activity when no part shows them.',
    'The list of dashboards and Edit appear by themselves when the server could not answer at first.',
    'Recent activity says why it could not be read, and Running now no longer says that no jobs are running before it knows.',
    'The list of new devices follows a changed type or vendor.',
    'In the message box of the bots, Bold shows the right state around headings, and web addresses with brackets are no longer cut off.',
    'Screen readers no longer hear that Overview is still loading, and the line of computer states no longer slides when reduced motion is on.',
    'Three scripts no longer say the last 1 days or the last 1 hours.',
  ]],
  ['1.1.661', [
    'The code of Connected apps and Company templates is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'An Active Directory group has one access rule. It could end up with two.',
    'Give access keeps the approval setting of a group that already has a rule, and forgets what the group before it had when you pick another one.',
    'An automatic rule no longer waits for an account that another rule wants approved.',
    'Closing the page while changes are applied or an app syncs no longer stops them.',
    'A strange answer from one app no longer stops the sync of the others. An app that lists something twice no longer breaks the page.',
    'Apps that send their accounts in small pages no longer lose some of them.',
    'Editing an app that somebody removed no longer brings it back.',
    'Working out access changes is 30 times faster with thousands of people.',
    'Google Workspace groups are read five at a time, and a damaged Google key gives a clear message.',
    'Access that was already there is no longer reported when Active Directory was down at the start.',
    'Pausing or removing several apps goes on when one fails.',
    'A setting that cannot be saved during an import is named, and the others are still saved.',
    'A template file with missing values is refused instead of giving a server error.',
    'An import that you cancelled stays cancelled, and the Import button no longer stays at Importing.',
  ]],
  ['1.1.660', [
    'The code of Bots is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'A bot no longer slows down in a busy Discord server.',
    'A bot that was removed from its Discord server says so, and works again when it is added back. It used to show Connecting for ever and hold up the other bots.',
    'A bot whose token was reset, or whose members intent was turned off, says why it stopped.',
    'A short outage at Discord while a bot signs in is tried again. It used to ask you to change a setting.',
    'A command that Discord does not answer says why, and a honeypot ban that fails is in the activity log.',
    'The rules cannot go in the honeypot channel, and a token that another bot uses is refused.',
    'The page of a bot updates by itself from the first time you open it, and only waits while you type.',
    'A change always goes to the bot you have open. It could go to the one you had open before.',
    'A double click no longer posts, adds a bot, makes a channel or bans someone twice.',
    'When one of several selected items cannot be deleted, the rest still are.',
    'Two people added quickly to the Never banned list are both kept.',
    'Members are read again each time you open the page, and stay in the list when that fails.',
    'Enter opens the selected row.',
  ]],
  ['1.1.659', [
    'The code of Roles and people is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'Script levels you changed but did not save no longer carry over to the next role you open.',
    'The page keeps updating after you open Name and tier, or close a role with unsaved permissions. What someone else changed no longer looks like your own change.',
    'A change to a role that is refused changes nothing. Part of it could be saved later, together with the next change.',
    'A local account is not made when it cannot have one of the roles asked for. It used to be made without that role and say nothing. Only a script that calls the server could run into this.',
    'A role you make while another list is open keeps its side panel open.',
    'An error goes away once the page can read the roles again.',
    'The list of roles opens ten times faster with 900 people in it.',
  ]],
  ['1.1.658', [
    'The code of Imaging is rewritten to our code rules: setups, images, boot media, new computers, and the server side. It looks and works as before, except for the fixes below.',
    'Setups, New computers and Images update by themselves, also when you come from another page. A capture shows its progress in the side panel.',
    'Run on computers checks who is online each time you open it.',
    'Opening one setup and then quickly another shows the last one you opened.',
    'Saving a setup and going to another page no longer pulls you back to Imaging.',
    'A capture that failed or stopped responding no longer blocks a new one with that name or computer.',
    'An image that is being sent carries on after a dropped connection. It used to stop the whole capture.',
    'An image that cannot be saved in the image folder says why.',
    'A new computer with a disk that cannot be read is listed. It used to get an error.',
    'In the USB drive window, a late answer from one computer no longer replaces the drives of the computer you selected.',
    'A setup that was skipped says Skipped, not Done.',
    'Enter opens the selected row in Setups, New computers and Images.',
    'There is no new client in this version.',
  ]],
  ['1.1.657', [
    'The code of Microsoft cloud and Sync is rewritten to our code rules, page and server. They look and work as before, except for the fixes below.',
    'An open Microsoft cloud page follows someone else connecting or disconnecting, without a refresh.',
    'Connecting to Microsoft carries on when the network drops for a moment near the end. A disconnect while it is being set up stays a disconnect.',
    'Disconnect works when Microsoft cannot be reached or the certificate cannot be read.',
    'A tenant without Exchange no longer hangs while it is connected.',
    'Setting up manually makes a new script when the certificate is lost.',
    'When Microsoft answers with something that cannot be read, the page says so.',
    'A sync that stops because of an error is logged as failed. One domain controller that fails no longer stops the sync for the others.',
    'A domain controller that stops answering shows as Unreachable.',
    'A newer change is shown when an older one of the same object was already copied.',
    'Last synced shows the date when it was not today.',
    'Copy ID works when the console is opened over http.',
    'There is no new client in this version.',
  ]],
  ['1.1.656', [
    'The code of Group Policy is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'A GPO whose settings cannot be read says why. It used to ask the server again and again without saying anything.',
    'Blocking inheritance on several OUs, or deleting several WMI filters, asks for the domain admin login once instead of once for each.',
    'Cancelling that login no longer says the GPOs were deleted. If some changes were already made, the page shows them.',
    'Linking several GPOs says how many links could not be created.',
    'Blocking inheritance with only the domain selected asks you to select an OU.',
    'After opening a GPO from a WMI filter, WMI filters in the menu works again.',
    'One damaged WMI filter in Active Directory no longer breaks the whole page.',
    'The activity log shows the name of a WMI filter, not its ID.',
    'The login window says how long the credentials are used: for this change only. It used to say 15 minutes, which was never true.',
    'The list of who made each backup is saved safely, so a crash cannot lose it.',
    'There is no new client in this version.',
  ]],
  ['1.1.655', [
    'The code of Network is rewritten to our code rules, page and server. It looks and works as before, except for the fixes below.',
    'A device is only called a smart device when the vendor really makes them. Anything made by a company with Engineering or Manufacturing in its name was one, because of the word ring.',
    'Devices from MikroTik, Amazon and LIFX are recognized by their vendor.',
    'Scan again no longer shows a device as offline when it blocks ping and only answers on a port such as HTTPS or SSH.',
    'Scan again on many devices is much faster: up to 24 are asked at the same time.',
    'A device whose address now belongs to another device is shown as offline.',
    'A job that waits for a scan to finish no longer reports the number of devices of the scan before it.',
    'Copying the address of a file share also works when the console is opened over http.',
    'Settings, Network: Ranges and Schedule in the menu led nowhere. Scanning takes their place.',
    'Saving a device that was removed in the meantime says so.',
    'The New sign over the first addresses of a range is no longer cut off.',
    'There is no new client in this version.',
  ]],
  ['1.1.654', [
    'The code of the org chart, the Attribute browser and On each computer is rewritten to our code rules. They look and work as before, except for the fixes below.',
    'On each computer opens again when a computer is in Devices twice, such as a reinstalled PC.',
    'On each computer no longer says it is reading for ever when the service account is removed during a read.',
    'On each computer: the side panel no longer cuts off the date under Last read.',
    'Org chart: it also opens when two people are each the manager of the other. It stayed empty in companies of up to 80 people.',
    'Org chart: it no longer opens tiny or off to the side when you left the page while it was loading.',
    'Org chart: the results of Find close when you click a button on the chart.',
    'Org chart: a chart downloaded in the evening no longer has the date of tomorrow in its name.',
    'Attribute browser: saving an attribute no longer goes back to the object you were on before.',
    'Attribute browser: when an object cannot be loaded, Copy DN and Export no longer use the one before it.',
    'Attribute browser: an error from Find goes away once a search works.',
    'There is no new client in this version.',
  ]],
  ['1.1.653', [
    'Sensors opens on Devices: every device with its pools or datastores, memory, CPU, disks with their temperature, hardware, VMs and apps. It takes the place of the tiles. Rows, Map and Charts are still under View.',
    'A server, its web page and its iDRAC are one device. When a vCenter is signed in, its ESXi hosts get their numbers from it and need no sign-in of their own.',
    'Edit on a device: drag its parts between four columns, take parts off and put them back, or do the same for every device of that kind. Name, group and sensors are in the same window.',
    'Select a part to see all of it: every disk with its model and serial number, every VM, snapshot tasks, replication and the hosts of a vCenter.',
    'New sensor type: UniFi, with clients, access points, switches, internet traffic, CPU and memory.',
    'A web page sensor for TrueNAS, Synology, ESXi, vCenter, iDRAC or UniFi has a Sign in link that adds the rest.',
    'TrueNAS is read over its current API, so it keeps working after TrueNAS removes the old one. It needs an https address: TrueNAS revokes an API key that is sent over http.',
    'Storage and VMware sensors also warn when memory is 90% used or more. New ones check every minute.',
    'Moving a device to another group moves all of its sensors.',
    'Add a sensor: the first saved credentials were selected even when they belonged to another type of device. Only credentials that type already uses are selected now.',
    'There is no new client in this version.',
  ]],
  ['1.1.652', [
    'The code of the Active Directory lists, menus and side panel is rewritten to our code rules. They look and work as before, except for the fixes below.',
    'Exporting selected users, groups or computers keeps the order of the list.',
    'Exporting the attributes of an object: a value that starts with = is saved as text, so Excel does not run it as a formula.',
    'Copying the members of a group: when they cannot be read, it says so. It used to say the group had no members.',
    'A list that could not be read shows its error on its own page. It could show up on another Active Directory page.',
    'Choosing groups or members: a slow answer for a window you closed can no longer fill the next one.',
    'Copying a name or an email address also works when the browser blocks the clipboard.',
    'Examples in boxes and messages use contoso.com.',
    'There is no new client in this version.',
  ]],
  ['1.1.651', [
    'Reloading a page shows the loading icon again, until the page is ready. The grey outline of the page is gone.',
    'The icon stays until the page has its data, for up to 4 seconds. It used to give up after 1.5 seconds and show a page that was still loading.',
    'Opening a page that has not been read yet shows grey placeholders, as before.',
    'There is no new client in this version.',
  ]],
  ['1.1.650', [
    'The code of the Active Directory windows is rewritten to our code rules: new user, new group, new computer, passwords, Browse for an OU and the service account. They look and work as before, except for the fixes below.',
    'Browse for an OU: a locked one, such as Domain Controllers, can no longer be picked with a double-click or Enter.',
    'Typing a new password for a user says that it worked.',
    'Settings, Active Directory: when Disconnect does not work, the reason shows on that page.',
    'Overview: Domain health is read again when the service account is set up or changed.',
    'There is no new client in this version.',
  ]],
  ['1.1.649', [
    'Watched programs are blocked automatically. The client ends one as it starts and blocks its file, so it cannot be started again. A file that arrives is blocked before anyone opens it.',
    'Allow, deleting the program from the list or turning Block the program off unblocks the file. When only a command line matches, as with PowerShell, the client ends that program and blocks no file.',
    'A new watched program has Block the program on to start with. Ones already on the list keep what they were set to.',
    'The red alert bar has Actions when a watched program sets it off: End program, Block network, and once it has ended, Allow this program for a false alarm.',
    'The bar says who ran the program and where, and whether it was ended, on up to two lines.',
    'Devices, Watched programs: the panel of a program lists what is allowed, and Remove puts the alert back.',
    'There is a new client in this version, 1.1.649. Older clients end a program and do not block its file. They also cannot say which PowerShell they saw, so it cannot be ended from the bar.',
  ]],
  ['1.1.648', [
    'The row you click is now slate with white words, and the one under the mouse a darker slate. The light grey is gone. This is on every page.',
    'Settings, Appearance: the accent is one of five colors by name, or Custom for one of your own. A lab on Teal, Indigo, Violet or Pink keeps its color as Custom.',
    'Pages no longer start as grey boxes. After a reload they are read in the background, and a page you come back to shows its list at once while it is read again.',
    'Overview: Servers, Accounts and Azure line up with the lists above them.',
    'There is no new client in this version.',
  ]],
  ['1.1.647', [
    'The server code for users, groups, computers, local accounts and Undo is rewritten to our code rules. The pages work as before.',
    'Two people pressing Undo on the same change at the same moment can no longer undo it twice.',
    'There is no new client in this version.',
  ]],
  ['1.1.646', [
    'The AD audit page shows its list again. It has been empty since 1.1.619.',
    'Domain health: one check that may not be read no longer takes the whole page down. It says Could not be read.',
    'Deleted objects no longer show leftover text such as DEL: in their names.',
    'The code behind the AD audit, Domain health, the Recycle Bin and the attribute browser is rewritten to our code rules.',
    'There is no new client in this version.',
  ]],
  ['1.1.645', [
    'The Active Directory code on the server is rewritten to our code rules. The pages work as before.',
    'A crash or power loss can no longer blank the Active Directory setup. It keeps a backup copy now.',
    'The note that a list stops at 1,000 no longer shows by mistake when your roles cover several OUs.',
    'There is no new client in this version.',
  ]],
  ['1.1.644', [
    'The row you click fills with light grey and dark words, and the one under the mouse with dark grey. It was purple before.',
    'This is on every page that had the purple fill: Overview, Links, Admin portals, alerts, notifications, packages, computer tools and list filters.',
    'Every part of Overview is one card, with rows that reach its edges and smaller corners.',
    'There is no new client in this version.',
  ]],
  ['1.1.643', [
    'The Links and Admin portals pages are rewritten to our code rules.',
    'Paste several addresses into Add a link and it switches to Bulk add with the list filled in.',
    'Before the first check, Links says Not checked yet instead of 0 of 9 up.',
    'Refreshing icons while links are ticked no longer stops halfway.',
    'If the browser blocks some tabs when you open several admin portals, you get the same help as on Links.',
    'There is no new client in this version.',
  ]],
  ['1.1.642', [
    'The server side of Links is rewritten to our code rules.',
    'Refresh icons now says when a site did not respond. Some links were counted as fine before.',
    'Importing links is one save instead of one for every link.',
    'The activity log says how many links had their alerts turned on or off, not just a number.',
    'There is no new client in this version.',
  ]],
  ['1.1.641', [
    'The server side of the activity log and the activity reports is rewritten to our code rules.',
    'The activity log and its reports have less to read. The older half of a full log is only opened when the days you picked go back that far.',
    'There is no new client in this version.',
  ]],
  ['1.1.640', [
    'The activity report pages are rewritten to our code rules: the Summary, the print preview and Settings, Reports.',
    'Their Actions menus work like the ones on every other list.',
    'An exported list of sent reports or notification channels has the full date. Notification channels wrote Today or Yesterday since 1.1.639.',
    'The activity log uses the name of an alert when its rule is changed, such as Computer stopped checking in. It wrote an internal name.',
    'The Summary shows 100% in full.',
    'There is no new client in this version.',
  ]],
  ['1.1.639', [
    'Used by on a notification channel now counts alert types and alerts too, and Delete warns about them. It only counted sensors and links before.',
    'New alert type and Add a notification channel are the first line in their lists.',
    'Alert rules fits the window. Its right side was off the page.',
    'On an alert, the text under What happens is no longer cut off.',
    'The lists on Alert rules, Notifications and Alerts have Export selected in the Actions menu.',
    'The code of the Alerts pages is rewritten to our code rules.',
    'There is no new client in this version.',
  ]],
  ['1.1.638', [
    'Reloading a page takes about half a second. It used to take almost two.',
    'A reload shows the top bar, the sidebar and the outline of the page right away, instead of the loading icon.',
    'The browser keeps the files of the console until a new version changes them, and the first visit downloads a third of what it did.',
    'The loading screen still shows on the first visit, when the server is slow, and when it cannot be reached. After two failed tries, Connection lost takes over.',
    'There is no new client in this version.',
  ]],
  ['1.1.637', [
    'An alert that does not get through, because the internet is out or Discord is busy, is sent again until it does, for up to a day.',
    'Failed sign-ins and lockouts during quiet hours are now sent when quiet hours end. Before, they were only written in the history.',
    'Restarting or updating the server no longer alerts again about computers that were already offline.',
    'Renaming a notification no longer stops it from getting alerts by severity.',
    'Emails about alerts now say what happened, not only which alert it was.',
    'The alert banner says at what time a computer last checked in.',
    'Changing the mail server of a notification asks for the password again, so the saved one never goes to another server.',
    'An alert goes to all of its notifications at the same time.',
    'The server no longer takes too long to stop for an update because of open pages.',
    'Cleaned up the server code of Alerts and Notifications.',
    'There is no new client in this version.',
  ]],
  ['1.1.636', [
    'Refreshing the page no longer shows a black window. Your lab icon and a moving line are there until the page is ready.',
    'There is no new client in this version.',
  ]],
  ['1.1.635', [
    'Editing a sensor on a computer your roles do not cover no longer moves it to another computer.',
    'Switching the type in Add a sensor after Check now no longer leaves you with a sensor that watches nothing.',
    'A trusted certificate now only counts for the address it came from.',
    'Closing the sensor form during Check now no longer makes it pop open again.',
    'The window of a sensor now updates while it is open.',
    'If the sensor form cannot read your computers or saved credentials, it says why.',
    'The console no longer asks for sensors every minute while you are on another page.',
    'Cleaned up the code of the Sensors page.',
    'There is no new client in this version.',
  ]],
  ['1.1.634', [
    'A sensor that goes down, comes back with a warning and goes down again now sends an alert the second time too.',
    'The same goes for a sensor that goes down again while its back up message waits for quiet hours to end.',
    'One device that hangs no longer holds up the checks and alerts of your other sensors.',
    'Check now only reaches services and drives on computers your roles cover.',
    'A Synology saved without Check now works right away.',
    'The wait time you pick for ping and DNS lookup is now used.',
    'vCenters with a long list of hosts or datastores are read to the end.',
    'Check now on an address that is not that type of device says so, where it used to give a server error.',
    'If you edit a sensor during a check, the old answer no longer lands on it.',
    'Quiet hours no longer fill the alert history with the same message.',
    'Sensor history is written to disk less often.',
    'Cleaned up the server code for sensors.',
    'There is no new client in this version.',
  ]],
  ['1.1.633', [
    'A job that waits, such as deleting an account after 90 days, checks it is still the same account. If someone new has that logon name, nothing is changed.',
    'If a job created the user and then failed, Retry goes on with that account.',
    'A step that takes too long now fails instead of staying on Running.',
    'One job that breaks no longer holds up the jobs of other people.',
    'After you move an offboarding to another date, a new reminder is sent the day before.',
    'Sign out of every computer only includes computers your roles cover, and says how many it left out.',
    'An OU that comes from a field is no longer filled in for the next run.',
    'Cleaned up the server code for jobs and workflows for people.',
    'There is no new client in this version.',
  ]],
  ['1.1.632', [
    'In a job for people, naming a new field no longer changes steps that already use another field.',
    'The Email step in a job that creates a user has a box for the address.',
    'Clicking a step right after typing in a box no longer misses the click.',
    'The side panel of a job or workflow for people no longer shows the runs of the one before it for a moment.',
    'After you edit an offboarding, Run now and Cancel the rest on the Offboarding tab work right away.',
    'Undoing a run that created a user also cancels its later jobs.',
    'Closing the scan window while it loads no longer shows an error.',
    'Cleaned up the code for jobs and workflows for people, and the scan window.',
    'There is no new client in this version.',
  ]],
  ['1.1.631', [
    'The side panel of a workflow for computers follows changes other people make while it is open.',
    'If enabling or deleting several workflows stops partway, the list shows which ones were changed.',
    'Deleting one workflow from the list no longer talks about several.',
    'Cleaned up the code for the Workflows page, choosing computers and script options.',
    'There is no new client in this version.',
  ]],
  ['1.1.630', [
    'The Queue side panel no longer says No output while the output of a computer is still loading.',
    'Opening a job or a Queue line from a link works when that page is already open.',
    'Leaving a job page before it has loaded no longer stops the Jobs list from updating.',
    'The Jobs list and the Queue follow a running job sooner after you open them.',
    'The runs of one job no longer show up in the side panel of another when the server is slow to answer.',
    'Dates in the Queue side panel show the year when they are about a year away or more.',
    'Retry, Mark as resolved and Choose ranges are white and underlined.',
    'Cleaned up the code for the Queue and Jobs pages.',
    'There is no new client in this version.',
  ]],
  ['1.1.629', [
    'Save and run says when a job did not run because no computers match, and why. Before, it said the job started.',
    'A job that found no computers shows No computers in the Queue. Before, it showed This server.',
    'Steps sent together with a deleted script or package say why they did not run.',
    'The Queue opens faster when it has a long history.',
    'Cleaned up the code for jobs, the Queue and workflows.',
    'There is no new client in this version.',
  ]],
  ['1.1.628', [
    'A computer that connects again while the approval list is full keeps its place. Before, it was removed from Devices.',
    'Removing a decommissioned computer now takes a role that may remove computers in its group.',
    'Pausing, resuming or cancelling many print jobs at once is faster.',
    'Cleaned up the code for clients, inventory, device policies, watched programs and print queues.',
    'There is no new client in this version.',
  ]],
  ['1.1.627', [
    'A job that waits for a computer that is off is no longer dropped when 200 newer jobs have run.',
    'Cancelling a job only cancels it on the computers your roles can see. Before, it was cancelled on all of them.',
    'Cleaned up the code that runs scripts, actions, workflows and WMI queries on computers.',
    'There is no new client in this version.',
  ]],
  ['1.1.626', [
    'Deploy the client lists every computer in the domain. Before, it stopped at 1,000 without saying so.',
    'Group Policy shows every GPO, OU and link in a domain with more than 1,000 of them. Deleting a GPO removes all of its links.',
    'The list of locations in Active Directory and the search for print servers are complete in large domains too.',
    'Reading the install log of one computer no longer reads the whole domain again.',
    'There is no new client in this version.',
  ]],
  ['1.1.625', [
    'Notes: what other people add or change shows by itself while the Notes tab is open.',
    'Notes: the Code button works again, and the box at the left of the toolbar always shows the kind of line you are on.',
    'Activity on a computer refreshes by itself. Before, changing the dates twice quickly could leave it loading.',
    'Decommissioned computers can be selected. Recommission, export or remove several at once under Actions.',
    'Deploy the client shows the new status right after you click Deploy or Stop deploying. Before, it could show the old one for up to a minute.',
    'Help requests: New notification is at the top of the list under Add.',
    'There is no new client in this version.',
  ]],
  ['1.1.624', [
    'Tools: work you start stays on the computer you started it on. Before, if you opened another computer while files were being deleted or uploaded, the rest was sent to that computer.',
    'Tools: an upload that takes longer than 10 minutes finishes. Before, it stopped partway and asked you to verify your identity.',
    'Tools: a download that stops early is recorded in the activity log as failed, not as downloaded.',
    'Tools fit the side panel when it is narrow. Files and Registry show the list under the tree, and the event log shows each message on its own line.',
    'Selecting a column heading sorts correctly in lists that refresh by themselves, such as Processes, Services and a print queue.',
    'Copy works when the console is opened over http://, also in the side panel.',
    'There is no new client in this version.',
  ]],
  ['1.1.623', [
    'A computer with a blocked network has the same side panel as every other computer. Its tabs were in two rows at the top and scrolled out of sight.',
    'Lists of computers load faster when there are many computers and groups.',
    'Settings, Devices says when it could not load the groups or the fields. Before, it kept showing the loading rows.',
    'Changing a secret field that is empty, and leaving it empty, no longer says it was saved.',
    'The Light theme has white text on red buttons, such as Block network and Delete. A link in a field is white and underlined, or black in Light.',
    'There is no new client in this version.',
  ]],
  ['1.1.622', [
    'Printers: after you select Pause printing, the printer stays marked as Paused and you can select Resume printing. Before, it went back to Ready within a minute.',
    'Printers: Print jobs keeps refreshing every 5 seconds after you open another list and come back. An open printer or print job also updates while you look at it.',
    'The side panel of a computer updates its software, updates, printers and Group Policy while it is open, such as after a job added a printer.',
    'Add printer opens at once. It no longer waits for the list of drivers.',
    'Devices reads a list once when you open it, not twice.',
    'There is no new client in this version.',
  ]],
  ['1.1.621', [
    'Local admins opens faster when there are many computers and domain users.',
    'Local admins: closing Confirm it is you stops there. It no longer goes on to say that changes failed.',
    'Device policies: the small grey mark next to Workflows is gone when there are no workflows.',
    'There is no new client in this version.',
  ]],
  ['1.1.620', [
    'Overview: Clear temp files… opens with Clear temp files selected. It opened with List services before.',
    'Run script: a role that can run a script but not see its text no longer gets an Edit a copy that does nothing.',
    'Scripts: the Category filter works.',
    'There is no new client in this version.',
  ]],
  ['1.1.619', [
    'Software, Software groups, Device policies and Watched programs: tick rows and the Actions button is there now, to install, export or delete several at once. It was hidden before.',
    'Closing the Confirm it is you window no longer says something was deleted when nothing was.',
    'A software group or package you are typing in stays as it is when your roles are read again.',
    'A software group that saved no longer shows an error when only the list could not be read again.',
    'There is no new client in this version.',
  ]],
  ['1.1.618', [
    'New software and Edit software: the page no longer jumps out from under you while it reads the installer.',
    'Switches and command lines stay with the installer type they were typed for, so an MSI no longer gets the switches of an EXE.',
    'A newer installer fills in its new version number, and an emptied path clears what was read from the old file.',
    'Save no longer gets stuck when the package saved but the list could not be read again.',
    'The server keeps one set of file settings in memory instead of 59.',
    'There is no new client in this version.',
  ]],
  ['1.1.617', [
    'A bot can post what it does in a channel, such as #bot-logs: honeypot catches, kicks and bans, deleted posts, members who agree to the rules, changes to the bot, and problems.',
    'On its Notifications page, pick one channel for all of these or a different one for each. A Discord bot can also make a private channel for them.',
    'There is no new client in this version.']],
  ['1.1.616', [
    'A Discord bot has a new page, Welcome. Pick the channel, who can type in it, and what is posted when someone joins, agrees to the rules, leaves, is kicked or banned, or boosts the server.',
    'Discord keeps writing the join and boost messages until you give them to the bot or write your own. Nobody is announced twice.',
    'There is no new client in this version.']],
  ['1.1.615', [
    'Every page in the sidebar has a part for Overview now: Wiki, Workflows, Queue, Scripts, Sensors, Active Directory, Microsoft 365 and the rest, 37 new ones.',
    'Edit dashboard lists them all at once, grouped like the sidebar, with a box to find one. Point at a part to see what it shows right now.',
    'You only see the parts of pages you can open.',
    'A help request that could not be sent keeps what the person asked for.',
    'There is no new client in this version.',
  ]],
  ['1.1.614', [
    'Preview as has the roles at the left and the people with that role at the right, so it works with 90 people or 900. The first line at the right is the role itself.',
    'Type a name or a username in the box at the top to find a person in any role. Someone with more than one role is under each of them.',
    'There is no new client in this version.',
  ]],
  ['1.1.613', [
    'The background stays behind the update screen from the download until the console opens again. Before, it went away while an update downloaded and installed, and came back after the reload.',
    'There is no new client in this version.',
  ]],
  ['1.1.612', [
    'Overview can have more than one dashboard. Give each one a name, and tick Everyone can use it to share it. Only the person who made it can change it, and anyone can make a copy.',
    'Preview as, on Overview, shows the console exactly as a role or a person has it: the same pages, computers and buttons. Stop in the bar at the top ends it.',
    'In a preview, an administrator can arrange the dashboard of that role or person, or copy it to their own Overview.',
    'Only administrators can preview now. Changes made in a preview are real, and logged under the name of the administrator.',
    'The weather is gone from Overview, with its settings and the last of the old banner pictures. The server no longer asks the National Weather Service for anything.',
    'The buttons in windows are smaller, and words you click are white and underlined instead of purple.',
    'There is no new client in this version.',
  ]],
  ['1.1.611', [
    'Overview has the same Actions button as every other list, beside Group by. Tick computers, select Actions, and choose what to do.',
    'When something in the menu is not for every computer you ticked, it says how many it is for, such as 2 of 3.',
    'Select a problem under What needs you and the button is what fixes it, such as Install updates, with the number of computers.',
    'Acknowledge all on the list of alerts is a button in the same place.',
    'There is no new client in this version.',
  ]],
  ['1.1.610', [
    'Overview is yours to arrange. Select Edit dashboard, drag a part to where you want it, and select Save. Everyone has their own.',
    'What is not on your dashboard is listed at the top while you edit. Drag one down to add it, or drag a part up there to take it off.',
    'New parts: Servers, Coming up, Accounts, Links, Certificates and a Note of your own.',
    'Overview shows the full list of computers, the worst first. Select something under What needs you and the list shows only those.',
    'Tick computers in that list and select Actions to fix several at once.',
    'Accounts lists who is locked out and whose password runs out, with Unlock and Reset password beside each name.',
    'The links that open a page, such as Open Devices, are white and underlined.',
    'There is no new client in this version.',
  ]],
  ['1.1.609', [
    'Links, Panels: each link is a card with its response time, when you last opened it and whether its alerts are on.',
    'The window that edits a link is a plain list of fields. Alerts is Off, or On with an alert type, and a line under it says what happens when the link goes down.',
    'New alert type in that list opens beside the link. Save makes the alert type and the link uses it.',
    'Every way back looks the same now: an arrow and Back to, above the name of the page, window or panel.',
    'Watching a link is called Alerts everywhere on Links.',
    'There is no new client in this version.',
  ]],
  ['1.1.608', [
    'Admin portals: select a portal and it opens in a new tab. The side panel is gone. A new column says whether the portal is in your links.',
    'Links has a new view, List: a row for each link, with its state, description, address, group, whether it is watched and its response time. Select a row to open the link.',
    'In the list, tick links and select Actions to open, move, watch, hide or delete several at once.',
    'There is no new client in this version.',
  ]],
  ['1.1.607', [
    'The banners are gone from every page. A page now starts with its name, how it is doing and its numbers on one line, with its buttons at the right.',
    'The date, the time and the weather are on Overview only. Turn the weather off or set the ZIP code under Settings, Appearance.',
    'Settings, Banner is gone with them. If you had turned the weather off there, it stays off.',
    'There is no new client in this version.',
  ]],
  ['1.1.606', [
    'The small colored dots are gone from the whole app. A status is now shown by the color of the word or the value itself, such as Pending or Critical, and a role by the color of its name.',
    'On Links, a link with an alarm has a shield, red while it is alerting. A link that does not respond says so in words.',
    'On the Network map, a new device has an orange outline.',
    'There is no new client in this version.',
  ]],
  ['1.1.605', [
    'See alerts, See checks and See devices on Overview open a window with the full list. Filter and sort it, tick the alerts you want and acknowledge them together. What to do on each line fixes the problem or opens the details.',
    'Everything you open from that window has a Back button, and the list is as you left it. New scan job has one too when you open it from Scan now.',
    'The colored dots in the sidebar are gone.',
    'There is no new client in this version.',
  ]],
  ['1.1.604', [
    'Restart, Install updates and Turn on BitLocker open a bigger window with every computer in a list, from Overview and from Devices. Filter, sort and group the list, and clear the tick of any computer you want to leave out.',
    'The window says how many people are signed in, how many updates will be installed and how many computers are offline. For one computer it is a small window without the list.',
    'Restart starts on Now when nobody is signed in and every computer is online. Otherwise it starts on 5 minutes, so people get a warning.',
    'The Rows per page box under a list has the same border as the other boxes.',
    'There is no new client in this version.',
  ]],
  ['1.1.603', [
    'Windows, menus, the side panel and pop-up messages have a new color: the same dark gray as the lists on your pages, instead of dark blue with a purple edge.',
    'In a list inside a window, a ticked row shows only its tick and is no longer filled in.',
    'On Overview, a count of 100 or more no longer runs into the name beside it.',
    'There is no new client in this version.',
  ]],
  ['1.1.602', [
    'On Overview, See alerts, See checks and See devices open at the side instead of taking you to another page. Alerts and new devices are listed by day, newest first, and a click opens one where it is, with the buttons that deal with it.',
    'The same alert on several computers is one line, so you can install updates on all of them or acknowledge them together.',
    'There is no new client in this version.',
  ]],
  ['1.1.601', [
    'Overview has a new part, What needs you. It has a line for each thing that is wrong on your computers, with what it means, which computers have it and a button to fix it. Alerts nobody has acknowledged, failed domain checks and new network devices are listed under them.',
    'Click a line to see only those computers in the list. While a job runs, its button shows how many computers are done.',
    'There is no new client in this version.',
  ]],
  ['1.1.600', [
    'The Honeypot page is easier to follow. Each part says what it is for at the left, with its boxes at the right: the trap channel, who is never banned, the message and the channel name.',
    'Who is never banned has a part of its own, and the next message and channel name are shown under when they change.',
    'There is no new client in this version.',
  ]],
  ['1.1.599', [
    'On the Rules and Posts pages of a bot, you write at the left and see the post at the right, half each.',
    'The box for a Discord bot formats as you type. A star and a space starts a list, and **words** turn bold. Every format also has a button above the box, and Discord text you paste comes in formatted. The message you write for the honeypot works the same way.',
    'The rules are posted as one text, so headings and lists show in Discord. The rules you already posted stay as they are until you save them. One post holds 4,096 characters.',
    'There is no new client in this version.',
  ]],
  ['1.1.598', [
    'You can scan the network without a scan job. On Network, select Scan now, choose the ranges and select Scan. The next time, the ranges you scanned last are already selected.',
    'To scan on a schedule, select Make a scan job in the same window. It keeps the ranges you chose. The scan jobs you already have, and the Scan the network step in a job, work as before.',
    'There is no new client in this version.',
  ]],
  ['1.1.597', [
    'Overview is new. Device health sorts every computer into Problem, Needs attention, Healthy or Offline, and under it you see what is wrong, such as a disk that is almost full, missing updates or a failed job. Select a colour or a problem to list only those computers.',
    'Next to the list, Running now shows how far each running job is, and Recent activity shows what was changed last. The picture on Overview, with its quote and monsters, and the dashboard cards are gone, along with their settings.',
    'There is a new client. It reports whether antivirus and BitLocker are on, for Overview and for Hardware in the side panel of a computer. BitLocker is not checked on servers.',
    'When you import a company template, the column that says new, different or already here is now called Status.',
    'On the Rules and Posts pages of a bot, the preview is under the box you write in, not at the far right of the screen.',
  ]],
  ['1.1.596', [
    'Company templates has Import. Choose a file you exported at another company, and the page shows what is new, what is different here and what is already here.',
    'Only what you select is imported. Open something that is different to see the version here next to the one in the file. It is not replaced unless you select it.',
    'Before the import, Rabbid Lab asks for what is different at every company, such as OUs, groups, shares and network ranges. A later file from the same template does not ask again.',
    'Jobs and workflows arrive disabled. Only administrators can import, and it asks you to verify your identity. There is no new client in this version.',
  ]],
  ['1.1.595', [
    'The Honeypot page is laid out in three parts: the channel, the message and the channel name. The message and the name each have their own schedule, with a day and a time, and Change now.',
    'You can write the message or pick the channel name yourself. The text shows its formatting as you type: bold, italic, underline, strikethrough, headings, small text, lists, quotes, links, code and spoilers.',
    'Never banned or kicked: add members or whole roles that the honeypot leaves alone, besides the staff it already does.',
    'In Discord, the answer to the Bans button deletes itself after 10 seconds. There is no new client in this version.',
  ]],
  ['1.1.594', [
    'Bots has a robot as its icon in the menu and in Search, in place of the message icon. There is no new client in this version.',
  ]],
  ['1.1.593', [
    'You can write the honeypot message yourself, with your own title and text, and see it as you type. It stays when the channel gets a new name. Switch wording asks before it writes over yours.',
    'The honeypot warning shows the picture your bot has on Discord, in place of the honey pot. A warning that is already posted is replaced by itself, also when you change that picture.',
    'Settings, Company templates holds a template for each kind of company you look after: the jobs, workflows, scripts, software, setups, device groups, policies, roles and alert types it gets. What something needs goes along with it.',
    'Export saves a template to one file, with the installers of your software packages if you want them. Passwords, users, computers and your domain are never in it. Importing the file at another company comes in a later version. There is no new client in this version.',
  ]],
  ['1.1.592', [
    'Fixed: faint dark rings around the icon on the loading screen. The background fades out before it reaches the icon and the text, with nothing painted over the page. There is no new client in this version.',
  ]],
  ['1.1.591', [
    'The honeypot of a Discord bot looks like a warning now: a big title, what happens, a honey pot and the number of bans. A warning that is already posted is replaced by itself.',
    'Add bot takes you through a brand new Discord bot: create it in the Developer Portal, paste its token, and add it to your server. The page continues by itself once the bot has joined. Add and set up another starts on the next bot.',
    'Switch wording on the Honeypot page words the warning another way, before you set it up or after, and shows how it looks. Switch name gives the channel another name. There is no new client in this version.',
  ]],
  ['1.1.590', [
    'Settings, Active Directory has the groups every new user joins, the OU for offboarded users, and the share for archived home folders. New user, Offboard and your jobs use them.',
    'Browse… is next to every OU list in the steps of a job and in the windows that run one, so you can pick the OU from the tree. There is no new client in this version.',
  ]],
  ['1.1.589', [
    'A Discord bot sets up its own honeypot: it makes a channel with a random name, and posts a warning that shows how many accounts it banned.',
    'The channel gets another name and a differently worded warning every day or every week, or when you select Change now. It is all on the Honeypot page of the bot. There is no new client in this version.',
  ]],
  ['1.1.588', [
    'Workflows for people run jobs too. Offboard a user runs Close the account, Remove access and Delete the account, each on its day. The first job in a new workflow decides whether it is for computers or people.',
    'Offboard has a new window: clear the steps the person does not need, and set the day of each job. Your workflows for people are converted by themselves.',
    'Fixed: the Queue showed an error instead of the list when a job had a schedule. There is no new client in this version.',
  ]],
  ['1.1.587', [
    'A workflow for computers now runs jobs: it says what starts it, on which computers, and which jobs run. New workflow is a page like New job.',
    'Your workflows are converted by themselves. Their steps are jobs, and the ones on a schedule are jobs on that schedule. There is no new client in this version.',
  ]],
  ['1.1.586', [
    'Workflows is one list, with no Computers and People tabs. A Category column says which each one is, and you can filter and group by it.',
    'Tick workflows to enable, disable or delete them together, whichever kind they are. There is no new client in this version.',
  ]],
  ['1.1.585', [
    'The Queue has the date and time in one column. Retry and Mark as resolved are words right after the error instead of buttons at the right edge. There is no new client in this version.',
  ]],
  ['1.1.584', [
    'The sign-in card is glass again and shows the background through. Everything else stays solid.',
    'An update of Rabbid Lab Dev no longer fails when a newer version comes out while it downloads. There is no new client in this version.',
  ]],
  ['1.1.583', [
    'A new page, Queue, lists every job for computers and people in one place: running, queued, failed, scheduled and finished, with how far each one is. It replaces Lifecycle and the Run history tab in Jobs.',
    'A job that failed shows its error in the list, with Retry and Mark as resolved beside it. Retry only runs on the computers it failed on.',
    'You can stop a running job, cancel a queued one, skip the next run of a schedule, or run a finished one again. There is no new client in this version.',
  ]],
  ['1.1.582', [
    'Nothing in the console is glass any more. Windows, search, menus, the side panel, toasts, the opening screen and the sign-in card are one solid colour, dark blue in the Dark theme, with a thin edge in your accent colour.',
    'Nothing blurs the page behind it now. The connection lost and update screens cover the whole page instead of showing it through.',
    'The settings that chose a glass style are gone: Style, the toast style and the sign-in card style. If you had one picked, you get the new look. The sign-in card is Whole card or Open left side.',
    'In the Light theme, the arrow in some drop-down boxes no longer repeats across the box. There is no new client in this version.',
  ]],
  ['1.1.581', [
    'A job can run on any mix of groups and computers. Add computers or groups, in New job, lists both with a find box and stays open, so you can click one, two or ten.',
    'Each one you add is a line you can remove. A computer that is in twice, by itself and in its group, runs the job once.',
    'A new job starts with no computers. All computers is something you add, so a job never runs everywhere because a box was left as it was.',
    'Install software and Run scripts choose computers the same way. Jobs you already have keep their computers. There is no new client in this version.',
  ]],
  ['1.1.580', [
    'Until Microsoft cloud is connected, Entra ID, Exchange, Microsoft 365 and Azure show their banner with the Connect card under it. The empty lists behind the card are gone.',
    'After you sign in, the lights run in the same place while it sets up, and then the lists come in.',
  ]],
  ['1.1.579', [
    'The client window has a larger ring. The connection and the time until the next check-in are inside it, and the two cards fill the window.',
    'Click a value in the client window to copy it, such as the IP address or the serial number.',
    'How to reach IT, from Help requests in Settings, still shows under the buttons if you filled it in.',
    'This version has a new client. It goes to three workstations first, then to the rest.',
  ]],
  ['1.1.578', [
    'Cancel and Move in Change group work again. Neither has done anything since 1.1.539, when groups for computers were added.',
    'Create group in Active Directory no longer runs Move as well. If Change group had been open before it, the computer picked there could move to the group picked there.',
    'The dotted background is gone from Connect on the Microsoft cloud pages and from the Change sign-in window.',
    'If Lifecycle cannot load, the reason now shows on that page. There is no new client in this version.',
  ]],
  ['1.1.577', [
    'Imaging installs Windows now. A new computer started from the boot media waits under New computers until someone approves it and picks its setup. Its disk is erased, and it gets the image, its name, the client and the steps of the setup.',
    'Reimage computers, on the side panel of a setup, does the same to computers you already have, now or at a set time. It is a job, user files can be copied to a shared folder first, and servers are never reimaged.',
    'Reimage is also a step in New job, a job can run on selected computers as well as on a group, and a workflow can run a job.',
    'Try it on a spare computer first: it has not run on a real one yet. The computer is not joined to a domain, and Windows asks for its first account when it starts. Boot media has to be downloaded again. This version has a new client.']],
  ['1.1.576', [
    'The sign-in page no longer says Welcome back. It does not keep or show the name, user name or picture of the last person who signed in.',
    'The Light theme can be read again: the sign-in card, the numbers under the banners, New job, and small colored text. The pictures in the banners look the same in every theme.',
    'Scripts has three new built-in scripts: Windows debloat: check lists the Windows extras most people never use, Windows debloat: turn off extras turns off the ones you select, and Windows debloat: undo puts them back. There is no new client in this version.']],
  ['1.1.575', [
    'Connection lost is now a countdown: the seconds until the next attempt in large numbers, then how much has loaded once the server answers. After two minutes it also says that the sign-in page opens when the server answers.',
    'The screen shown during an update can now be read in the Light theme. There is no new client in this version.']],
  ['1.1.574', [
    'A client that keeps connecting but never checks in is now one row in Devices, one line in the activity log and one alert, however often it tries. It also no longer starts a workflow on every try. There is no new client in this version.']],
  ['1.1.573', [
    'A new client no longer goes to every computer at once. Three workstations get it first, the other workstations a day after those three work, servers a day later, and domain controllers one at a time. There is nothing to set up.',
    'If a computer goes back to its old client, or several do not check in again after the update, no other computer gets it. A line above the list in Devices says which computer it was, and the alert A client update is rolled back covers both.',
    'The alert now also works when the new client never reached the server at all. It missed that before.',
    'A computer whose client keeps connecting but never checks in is listed once in Devices, not once for every try.',
    'Update client under Actions still updates the selected computers right away. This version has a new client.']],
  ['1.1.571', [
    'The client has its own version number now, which changes only when the client does. Most updates no longer install anything on your computers. This one does, once.']],
  ['1.1.570', [
    'A client update that does not work is now undone. The client keeps a copy of itself before it updates. If the new client is not running, or does not check in within about 20 minutes while the server is reachable, the previous client is put back and that version is skipped. This covers every update after this one.',
    'A computer that went back shows Client rolled back in its activity, and the new alert A client update is rolled back can tell you.']],
  ['1.1.569', [
    'The built-in script Largest folders is removed.']],
  ['1.1.568', [
    'New Run scripts page: select scripts in the library, then Run scripts. Pick the computers, run them now or on a schedule, and choose whether the rest still run when one fails. Clients older than this version stop at the first script that fails.',
    'There are 27 more built-in scripts, and many now ask what they need: which services to restart, from a list of the services on your computers, which update to uninstall or which address to test. Jobs, workflows and imaging setups ask the same.',
    'Restart a service is now Restart, start or stop services, and moved from the Fixes category to Software and settings. Check that the roles that use it have that category.']],
  ['1.1.567', [
    'While an update installs, the console shows the lab icon, a line that fills and what is happening, in the same place as the opening screen. It replaces the window with the ring and the steps.']],
  ['1.1.566', [
    'Add bot now asks which bot first, Discord, Slack or Teams, and then opens its setup. Slack bots send notifications and write posts. Teams bots send notifications through a webhook address for each channel. None of them needs this server open to the internet.',
    'Start, Stop and Restart on a bot page wait until the bot is online, or say why it is not. An administrator of the server can also add a bot from a command prompt with --add-bot.']],
  ['1.1.565', [
    'New Bots page under Apps: run your own Discord bots on this server. Paste a bot token and pick a channel for each thing it posts: jobs and workflows that complete or fail, alerts, and new computers waiting for approval.',
    'Each bot has its own page to start, stop and restart it, post the rules, set a honeypot channel, write posts, turn commands on or off, and manage members and channels. Slack and Teams are not included yet.']],
  ['1.1.564', [
    'New Images on Imaging: capture Windows from a reference computer, with the software you put on it, and keep it as an image. Sysprep resets the reference computer, so use a virtual machine and take a checkpoint first.',
    'The image is saved on this server or on a share you pick, and its progress shows in the list. Installing an image on a new computer comes next. Boot media made before this version is made again the first time you use it.']],
  ['1.1.563', [
    'Boot media works on old and new computers. A USB drive has a partition for each of the Secure Boot certificates from Microsoft, 2011 and 2023. If a computer refuses it, select the second entry for the USB drive in the boot menu.',
    'The ISO file comes with either certificate, and a USB drive can be made for only the 2023 one. Boot media made before this version is made again the first time you use it.']],
  ['1.1.562', [
    'New boot media on Imaging: make a USB drive, or download an ISO file or a boot image, and start a new computer from it. It is made on this server with the Windows ADK from Microsoft, which Imaging can install for you.',
    'A computer started from it connects to this server and waits under New computers, with its serial number, model and MAC address. Nothing on it is changed. Installing Windows on it from Rabbid Lab comes later.']],
  ['1.1.561', [
    'When you are signed out automatically, such as for inactivity, the sign-in page no longer shows your name, picture or username.']],
  ['1.1.560', [
    'Restart and Shut down on a computer have a timer you pick, from immediately up to 8 hours. Picking a new time replaces a timer that is already counting down.']],
  ['1.1.559', [
    'Shut down on a computer can run immediately, as well as after a five-minute warning. Pick it under When in the Shut down window. Immediately closes open apps, and unsaved work is lost.']],
  ['1.1.558', [
    'Install on computers on Software opens an Install software page laid out like New job: General, then Software with software groups and packages in order, Computers, Schedule and Settings. Add software finds more by name or publisher.',
    'Install saves it as a job. One that runs now opens Run history, and one for a set time waits in Jobs. Jobs also have a new step, Install a software group, which installs its packages in order.']],
  ['1.1.557', [
    'New software groups on Software, such as Help desk software: packages that install together, one after another. Make one on the Software groups tab, and install it from its panel with Install on computers.',
    'On a group page, type a package name or publisher in the search box to add it, and move packages up or down to set the order.']],
  ['1.1.556', [
    'Headings use standard names. A job has General, Steps, Computers, Schedule and Settings, and a setup starts with General.',
    'Other labels changed the same way, such as Error and Recommended action in panels, Visible to on Links, Allowed roles on scripts, Permissions on roles and Failure alert on the Jobs list.']],
  ['1.1.555', [
    'The on/off switch is gone. A setting on its own row has a box with Off and On, and the one pressed is how it is now.',
    'Permissions in a role, offboarding steps and options with their own words beside them, such as Hide empty and Turned on, are tick boxes.']],
  ['1.1.554', [
    'New Imaging page with setups. A setup is blocks of steps that set a computer up, and blocks are shared: change one and every setup with it changes. Run a setup on computers that have Windows and the client, and it shows under Run history.',
    'Steps include Windows updates, restarts, software from Software, workflows and scripts, and three new ones that jobs can use too: Turn on BitLocker with the recovery key in Active Directory, Set the power plan, and Remove built-in apps.',
    'In a job or setup, the steps after a restart now wait for the computer to start again, instead of running during the 5 minute countdown.']],
  ['1.1.553', [
    'Installs under Devices is now Software. Besides winget packages, it takes MSI and EXE installers and PowerShell scripts on a file share.',
    'New software and Edit open a page of their own. Choose the installer type down the left, and only the settings for that type show: installer path, install command, detection rule, install behavior and uninstall command. Pre- and post-install steps and additional files are optional settings you tick.',
    'The product code of an MSI is read from the file. MSI, EXE and script packages run command lines as Local System, so saving them also needs Edit scripts.']],
  ['1.1.552', [
    'Scripts are in categories: Checks, Domain, Fixes and Software and settings, and any you add. A role has a level for each category under Scripts it runs: No access, Run, View and run, View, run and edit, or all of it with delete. Run scripts is no longer a permission of its own.',
    'Every category is the level each category follows unless it is set apart. A script can be in several categories, and then a role needs access to all of them. A script can also have levels of its own for each role, set in its panel or on the role.',
    'Roles that ran scripts run every category, and roles that managed scripts view, run, edit and delete every one.']],
  ['1.1.551', [
    'Setup has a new step, Name this install, for the name people see on their computers. It suggests the name of the domain. With Contoso, Installed apps lists the client as Contoso Client on every computer and the server as Contoso Server (Rabbid Lab).',
    'The client menu and window show the name too, and the console keeps its own. Change it later in Settings, Appearance. Computers follow at their next check-in.']],
  ['1.1.550', [
    'Windows, the opening screen and the update window are now Tinted glass: the colour of the theme at 80%, a stronger blur, and an edge in the accent colour. They no longer follow the sign-in card, which stays Black glass.',
    'Tinted glass is also a choice for the whole app, each part, toasts and the sign-in card, in Settings, Appearance and Brand. To have windows follow the sign-in card again, choose Same as the sign-in card.']],
  ['1.1.549', [
    'Workflows for computers now have drafts. In the workflow window, Save draft keeps your changes off computers, which keep running the published workflow until you select Publish.',
    'The side panel shows a draft and how many things it changes, with Publish and Discard the draft. The Workflows list has a Published column.',
    'A new workflow saved as a draft runs nowhere, not even with Run now or from a job, until it is published.']],
  ['1.1.548', [
    'Panic mode is gone: its section in Settings, Sign-in, its line in the account menu and in Ctrl+K, its permission and its alert.',
    'If it was on, it is off now: everyone can sign in again and computers are sent their jobs.',
    'To cut one computer off the network while it stays connected to Rabbid Lab, use Block network on the computer.']],
  ['1.1.547', [
    'Network scanning is off until someone sets it up. Nothing is pinged or probed until there is a scan job, and Network says so in a box with Set up network scanning.',
    'A scan job is a job like any other, in Automation, Jobs. Its window lists every range: the networks of this server, the subnets of each Active Directory site, and ranges typed in before. Tick ranges or a whole site, or type them into Targets.',
    'A scan job also sets when it scans on its own, its ping settings, whether found devices are watched every 15 minutes (printers with their toner), and whether devices are asked for their web page, certificate and SSH banner.',
    'Network lists its scan jobs under Scanned by, and Scan now runs them one after another. A VPN connection on the server is listed but never chosen by itself.',
    'A job can now run only when someone selects Run now. The ranges and schedule in Settings, Network are gone, so the old daily scan stops until a scan job is made.']],
  ['1.1.546', [
    'Automation now holds everything that runs by itself or on many computers: Jobs, Workflows, Scripts and Lifecycle.',
    'Jobs has two tabs, Scheduled and Run history. Run history lists everything run on computers, by hand, by a workflow or by a job.',
    'There is one Workflows page, with a tab for computers and a tab for people. The script library has a page of its own.',
    'Devices, Tools keeps WMI query, Installs and Deploy the client. Old links to Scripts, Run history and Workflows under Devices open their new places.']],
  ['1.1.545', [
    'A drop-down list now opens joined to its box, as one piece: no gap, no shadow, the chosen line filled with its check at the right end.',
    'When there is little room under a box, its list stays below and gets shorter with a scroll bar, and opens above only when even that does not fit.']],
  ['1.1.544', [
    'A Jobs page under Automation: steps that run in order on a group of computers or on this server, once or on a schedule, like scheduled tasks. A job can run a script or a device workflow, install Windows updates or an app, restart, shut down, refresh Group Policy, send a message, scan the network or wake computers up.',
    'A job can repeat every 5 or 15 minutes, every hour, day, weekday, week or month, and stop on a date or after a number of runs. A failed run can be tried again on the computers it failed on, and can send the new alert A job fails.',
    'Devices, Jobs is now Run history. It lists everything run on computers, by hand, by a workflow or by a job.',
    'New permissions View jobs and Manage jobs. Roles that manage device workflows get both.']],
  ['1.1.543', [
    'The sign-in background no longer stops moving for good. It could freeze after the page was hidden and shown again, or stay still after Windows animation effects were turned back on.']],
  ['1.1.542', [
    'Access for a set time, which 1.1.541 added, is removed. A role is given with no end or until a date, as it was before.',
    'The activity log says when an assignment ends as a date and time in UTC. The date alone could read a day late.']],
  ['1.1.540', [
    'Device policies: each group of computers uses one, under Devices, Device policies. A policy holds the workflows that run on its computers, what the client does about watched programs, after how long a computer that stops checking in is alerted on, whether the client shows Ask IT for help and sends pictures of the screens, and the uninstall lock. A group inside another uses the same policy until it is given its own.',
    'What was one setting for every computer became two policies to start with, Servers and Workstations, set as your lab was. A role has a level for each policy, set under Device policies on the role: No access, View, View and edit, or all of it with delete. Roles that could change the Devices settings view and edit every policy.']],
  ['1.1.539', [
    'Groups for computers replace the three computer tiers. Every computer is in one group: Servers, Domain controllers, Workstations or Laptops by itself, or a group you make in Settings, Devices and move it to with Change group. A role has a level in each group, set under Device access on the role: No access, View, View and run, View, run and change, or all of it with remove.',
    'A computer in a group where your roles have no level is not shown to you anywhere. A group of its own starts with nobody in it but Administrator, and a group inside another follows it until a role is given its own level there. Tier 0 became Servers and tier 2 Workstations, and every role keeps what it did.']],
  ['1.1.538', [
    'Fields on computers: make your own in Settings, Devices, such as an asset tag, a location or when the warranty ends. They show on a computer’s Summary tab, where they are filled in, and each is a column you can turn on in Devices. A field is text, a number, a date, a list, yes or no, a link or a secret.',
    'A secret field, such as a BIOS password, shows as dots. Only roles with See secret fields can show it, for 30 seconds, and each time is in the activity log. Changing fields and making them are permissions of their own.']],
  ['1.1.537', [
    'Devices: a computer that is pending approval can be rejected. It stays in the list as Rejected, so it cannot ask again unseen, and its client stops asking. Allow again puts it back.',
    'Devices: Decommission, under Actions, is for a computer that is leaving. Its client is uninstalled and the computer moves to a Decommissioned tab with its jobs, notes, activity and inventory. Recommission brings it back, and so does installing the client on it again.',
    'Roles have three new permissions: View new computers, Reject new computers and Decommission computers. Roles that saw computers still see the ones that wait, and roles that could remove computers can reject and decommission them.']],
  ['1.1.536', [
    'Sensors has a View drop-down like the one on Links, with a small picture of your own sensors in each view: Tiles, Rows and two new ones. Map draws every sensor as a hexagon in its group, coloured by state or by response time, temperature, free space or battery. Charts gives each sensor a row of small charts over the last hour.']],
  ['1.1.535', [
    'Roles and people has the page to itself, laid out like Active Directory. Roles, Assignments, People and Local accounts are listed down the left, each with views that count what is in them, such as No MFA or With an end date. The open list has the same filter bar as Devices in place of the search box, and Settings is one click back.']],
  ['1.1.534', [
    'Company sign-in is set on each account now. In Roles and people, People has a Signs in with column: tick people and choose Change sign-in from Actions, or open one person and change the box in their panel. An account set to Microsoft 365 or Google Workspace can’t use its password from another computer, and one left on its password can’t use the company’s button.',
    'Turning company sign-in on no longer switches anyone. If it was already on, every account is back on its password and code until you set it.']],
  ['1.1.533', [
    'Connecting Microsoft cloud: Connect opens Microsoft’s own sign-in in a window, with no code to type, and takes a Privileged Role Administrator as well as a Global Administrator. It works in a browser on the server itself. From any other computer, Set up manually gives you a script to run and takes the two IDs it prints, so no administrator signs in to Rabbid Lab at all.',
    'Rabbid Lab’s app in your tenant only reads now: six Microsoft Graph permissions where it asked for fourteen, and the Global Reader role where it took Exchange Administrator. If connecting fails part way, the app registration it started is deleted again.']],
  ['1.1.532', [
    'The Connect card on the Microsoft cloud pages is one drawing: your lab’s icon, your sign-in, Microsoft, and what Rabbid Lab reads from Entra ID, Exchange, Microsoft 365 and Azure. After you sign in, the whole page shows the step it is on, such as Step 2 of 5, in place of a card that grew a line at a time.',
  ]],
  ['1.1.531', [
    'The sign-in page greets the last person who signed in on that browser by name, with their picture or their initials, and fills in their user name. Not you? forgets them there, and so does Sign out. Your picture is set in Settings, Account: your Microsoft 365 picture while Microsoft cloud is connected, or one you choose.',
  ]],
  ['1.1.530', [
    'An icon you upload that is not square keeps its own shape in the top bar, the opening screen, Settings, reports, the browser tab and the client on each computer. Before, it was squashed or cropped.',
  ]],
  ['1.1.529', [
    'A simpler opening screen: the lab icon, a line under it that fills as the console opens, and what it is reading under that. No window. It takes the place of Squares in Settings, Appearance, Opening screen.',
  ]],
  ['1.1.528', [
    'Security fixes for the client and the server. Every computer updates its client by itself.',
    'Allow scripts and actions, turned off in Group Policy, now also stops the PowerShell prompt, ending processes, services, and changes to files and the registry. Reading them still works.',
    'A computer connected without a fingerprint now keeps the server key after its first check-in, as computers connected from the console download do.',
    'A computer that reports a new name gets a note in its activity, flagged when another computer in Devices has that name.',
    'A computer sends at most 20 new watched program alerts an hour, and alerts in Discord and Slack never ping the whole channel.',
  ]],
  ['1.1.527', [
    'Sign in with Microsoft 365 or Google Workspace. Set it up and try it in Settings, Sign-in, Company accounts. Once it is on, it is the only way in for AD accounts, except on the server itself.',
    'When Microsoft or Google says it skipped its own second step, Rabbid Lab asks for its authenticator code before you are in.',
  ]],
  ['1.1.526', [
    'Rabbid Lab now runs on .NET 11, the newest version of .NET. The installer still carries everything it needs, so there is nothing else to install.',
  ]],
  ['1.1.525', [
    'Links: in Pictures, a picture no longer has an address bar across its top. The address is under the name already.',
  ]],
  ['1.1.524', [
    'Links: six new views in place of Rows, Tiles, Links and Icons: Panels, No boxes, Big logos, Pictures, Board and Folders. One view button opens them, each with a small picture of your own links that way, and your view is kept with your account.',
    'On the Board, Arrange beside a group makes each link small, wide or big. In Folders, a group opens over the page as a window of big logos. Big logos shows the links you opened lately first, and with a search typed, Enter opens the first link it leaves.',
  ]],
  ['1.1.523', [
    'Roles: Permissions has a sentence of what the role can do, a find box, and each area with a level (No access, View only or Everything). An area opens on its permissions, each with its own switch. Changes wait in a bar at the foot until Save changes. No Edit button first.',
    'New role opens a window: start from a blank role, a template (Help desk, IT staff, Read-only or Everything) or a copy of a role, then name it and change anything before Create role. Copy role opens the same window.',
  ]],
  ['1.1.522', [
    'Sensors: a list down the left, as Devices has: all sensors, each state with its count (Warning in amber, Down in red) and each kind of check, then Alert rules, Notifications and Saved credentials. Picking one shows only those sensors.',
    'A sensor opens in a window with its parts down the left: What it reports, Status, About it and On its card. Check now, Pause, Send a test alert and Edit are under one Actions at the top.',
    'On its card: pick the four things a server, storage or VMware card shows and their order, with arrows to move one and a cross to take one off. Same for every sensor of a kind sets them all at once.',
  ]],
  ['1.1.521', [
    'The side panel is now a flyout, 820 px wide. Its parts are listed down the left like the pages in the sidebar, each with its icon and count, and the one you are on shows at the right under its name. Sections sit under small labelled lines instead of in cards.',
    'The facts under the name show on the first part only. In a narrow window the parts stay as tabs across the top.',
  ]],
  ['1.1.520', [
    'Links: the banner has the page icon and its name, with one label beside it: All up, or how many are down or not responding (point at it to see which). The time, the day and the weather are at the right, as on Overview. The line under the name is gone.',
    'Under the groups down the left: how many links are up, the time to the next check (press it to check every link now), and when the last check ran and how long it took. A group with a link down says how many.',
  ]],
  ['1.1.519', [
    'Sign-in: the line under the lab name is gone. The left side of the card has only your tagline and the name; the domain is said once, on the right, where Change switches it.',
  ]],
  ['1.1.518', [
    'Links: the cards are tidier. The name has Watched beside it and the address under it, and the description shows when you point at the name. Under them are up to four figures, split by thin lines.',
    'The figures are picked in Edit, on the card itself: select one to put another in its place or take it off, or Add a figure. They start as Answer time, Last opened and Who sees it, and are the same on every card, kept in this browser.',
    'The figures to pick from: Answer time, Last opened, Opened this week, Who sees it, Where (in the lab or on the internet), This week (for a watched link) and Certificate (days until it runs out, read from the check made anyway).',
    'Last opened and Opened this week are yours alone: a link you open from Links is noted for you, and nobody else sees it.',
  ]],
  ['1.1.517', [
    'What needs you: a flask by your name in the top bar fills, with a count, as things wait on you. It opens a list of them: computers waiting for approval, alerts not acknowledged, an update ready to install and accounts that are locked out. Only what your roles let you act on is listed.',
    'Each line opens its page, and its button does the thing there: Approve, Acknowledge, Install or Unlock. With more than three computers waiting, or more than one account locked out, the line has no button and opens the page, so each is seen first.',
    'An open menu in the top bar is over the toasts, so a toast no longer covers the line being pressed.',
  ]],
  ['1.1.516', [
    'Banner: at Christmas the snowfall follows the weather at the lab. It falls when it is snowing there, or when Weather is off, and not on a clear, cloudy, windy or foggy day.',
  ]],
  ['1.1.515', [
    'Top bar: the line under the lab name is in plain small words, like the role under your name.',
    'Panic mode: the Turn off window now says that people workflows and offboarding stages that came due while it was on run once it is off.',
  ]],
  ['1.1.514', [
    'Panic mode, in Settings, Sign-in: everyone is signed out, nobody can sign in, and nothing is sent to any computer (no jobs, scripts, tools, installs or workflows, and no Active Directory changes) until it is turned off. Waiting jobs are cancelled. Computers keep checking in.',
    'It is turned on from Settings, from Ctrl+K by typing panic, or by holding Panic mode at the foot of the account menu. Each asks you to type PANIC and to confirm it is you.',
    'It is turned off on the server itself by an administrator, or from its command line with --panic off. Other computers only see that sign-in is turned off.',
    'A new permission, Turn on panic mode, and a new alert, Panic mode is turned on or off.',
  ]],
  ['1.1.513', [
    'Your role shows under your name in the top bar on every page.',
    'The role chips in the account menu open that role: how you have it, where it counts, until when, and what it can and cannot do. Nothing can be changed there.',
    'Settings, Account has Your roles and What you can do: every area, opening on each permission, Yes or No.',
    'Roles and people: the Sessions area has its icon.',
  ]],
  ['1.1.512', [
    'A choice of a few (Today, 7 days, 30 days and the like) is one box with the chosen one filled, on every page.',
    'A box with something to copy is clicked to copy it: the install command under Add computers, and a password Rabbid Lab made.',
    'A button shows a ring and what it is doing (Saving, Checking, Sending) while it works.',
    'Tools, command line: the Runs as tabs are underlined like every other tab.',
    'Workflows: a group chip is larger, with its remove button inside it.',
    'Read the notice on the sign-in page and Fix in Settings end in a chevron.',
  ]],
  ['1.1.511', [
    'Banner: rain falls smoothly again. Since 1.1.503 it moved 30 times a second like the snow, which made fast rain look choppy. Snow and cloud still move 30 times a second.',
  ]],
  ['1.1.510', [
    'Banner: at Christmas it no longer snows while it is raining or storming at the lab. The rain falls by itself.',
    'Code comments in the server and console are shorter. Nothing works differently.',
  ]],
  ['1.1.509', [
    'Settings, Devices: Recovery file. Make a file that holds the identity of this server and the uninstall code of every computer, encrypted with a passphrase. If the server is lost and built again at the same address, restoring the file there makes it the same server to its computers: they take the new certificate by themselves, check in as before, and their uninstall codes work. Without it, every client has to be removed and installed again.',
    'Roles: Make and restore the recovery file is a new permission, under Devices.',
  ]],
  ['1.1.508', [
    'Client: a second service, Rabbid Lab Client Guard, keeps the Rabbid Lab Client service running on a computer that is locked to its server, and is kept by it. A service that is stopped is started again within a few minutes, and one that is removed is put back by repairing the client. Nothing is kept while uninstalling is allowed, or while an installer runs.',
    'While a computer is locked, or its network is blocked, administrators at the computer cannot stop, disable or delete either service. The uninstall code, Allow uninstall in Devices and the days without the server lift it. An administrator who takes ownership of a service can still get round it.',
    'Remove-RabbidLabClient.ps1 still works on a locked computer: it puts the services back to the usual permissions first.',
  ]],
  ['1.1.507', [
    'Alerts: three more things an alert can be for, in New alert with the rest. Someone signs in to or out of a computer (Devices), told by its client as it happens, from client 1.1.507. An action is run on a computer (Rabbid Lab): a job, a script, the command line, files, the registry, or blocking its network. Many commands from one person (Rabbid Lab): 20 actions in 10 minutes to start with.',
    'Devices: sign-ins and sign-outs are on the Activity tab of a computer.',
  ]],
  ['1.1.506', [
    'Devices: Block network cuts a computer off from the network and the internet, and Unblock network opens it again. It is in both Actions menus, as a switch under Network in the side panel of a computer, and on a new Blocked tab. A blocked computer stays connected to Rabbid Lab, so it can still be worked on and unblocked, and the block stays through a restart. Clients from 1.1.506.',
    'A blocked computer that is out of contact is unblocked as soon as it is back. Until then it is unblocked at the computer with its uninstall code, or by an administrator of the computer after 24 hours without the server. The person at a blocked computer sees a window that says IT blocked the network.',
    'Watched programs: an entry can block the network of the computer when its program is seen starting or running. Never on a domain controller, and never on the Rabbid Lab server.',
    'Roles: Block network is a new permission, under Devices. Remove-RabbidLabClient.ps1 takes a block away too.',
  ]],
  ['1.1.505', [
    'Devices: Watched programs is a new tab beside Computers. Each client looks for the programs on the list as they start, are installed or their file arrives, matched by file name, the name or publisher stored in the file, text inside it, its hash or its command line, so a renamed copy is still seen. A program can be ended as it starts. Mimikatz, Rubeus and LaZagne are on the list to start with.',
    'Alerts: A watched program is seen is a new alert under Devices. To start with it is critical and goes to the Console banner. An alert that names one program takes the place of the one for any program.',
    'Roles: Change watched programs is a new permission, under Devices.',
  ]],
  ['1.1.504', [
    'Alerts: Console banner is a new notification channel, always in the list under Settings, Notifications. An alert sent to it shows as a red row across every page, with a siren, until someone acknowledges it. Tick it in Send to on an alert or an alert type, or set which severities it gets.',
    'Roles: See alert banners is a new permission, under Sensors. Administrators have it. Give it to any other role that should see the banners and acknowledge them.',
  ]],
  ['1.1.503', [
    'Banner: falling snow, rain and drifting cloud now move 30 times a second, not once for every screen refresh, so the banner costs the computer less while it is open.',
  ]],
  ['1.1.502', [
    'Opening screen: a wall of squares fills as the console opens, in place of the map, and the small labels are gone (Server online, Opening the console, the step count and Opening). Settings, Appearance, Opening screen now calls the window Squares.',
  ]],
  ['1.1.501', [
    'Opening screen: the Map window is smaller, 720 wide in place of 980.',
  ]],
  ['1.1.500', [
    'Opening screen: a new wide window in place of With each read. It shows the percent in large figures, what the console is reading, a map of the lab that lights up as it is read, and a strip of ticks along the foot. Settings, Appearance, Opening screen calls it Map.',
  ]],
  ['1.1.499', [
    'Sign-in: setting Rabbid Lab up from another computer now takes a setup code from the server. It is in setup-code.txt in the data folder, in the server log, and printed by RabbidLab.Server --setup-code. On the server itself nothing changes.',
    'MFA: a reset whose one-time code expired no longer lets the password alone set up a new authenticator app. Reset MFA for that person again; People shows Reset expired.',
    'Sign-in: people coming through a proxy or tunnel on the same computer as Rabbid Lab no longer count as the server itself, so lockouts and limits apply to them.',
    'Local account passwords are hashed with 600,000 rounds, upgraded at the next sign-in, and very common passwords are refused.',
    'The web server no longer names itself in answers, and AllowedHosts in console.json limits which names the console answers to.',
  ]],
  ['1.1.498', [
    'Banner: fixed the banner sometimes coming up black, with only the moon showing, after the console started. It stayed black until the window was resized.',
  ]],
  ['1.1.497', [
    'Links: Hide and Edit on a link work on the first click. When the pointer moved a little while the button was down, the link was picked up to be dragged and the click was lost, so it took a second click.',
  ]],
  ['1.1.496', [
    'Links: the Edit link window is new. The card itself is the form: its name, description and address are the boxes, and its picture opens the icon choices. Group, Who sees it and Alert when down are three lists under it, with New group and New alert type as the first line. Add a link is as it was. Refresh from the site no longer replaces the name when the site cannot be read.',
  ]],
  ['1.1.495', [
    'Network: a device shows what it serves and lets you open it. Its panel lists Open ports as a grid, a row for each way in with what it opens and one button: web pages open in a new tab, SSH, SFTP, FTP and Telnet go to the app this PC opens them with, Remote Desktop downloads a file to open, and a share copies its path. The list has a Services column with a tag for each, which opens it without opening the device.',
  ]],
  ['1.1.494', [
    'Search: the window has a preview at the right of what is highlighted, with its facts and what you can do to it. The right arrow moves into that list. Actions opens the thing in its own panel with its whole Actions menu open, and Reset password, Unlock account, Add members and Scan again go straight to it. Shapes: every oval count, badge, chip and switch is now a rounded rectangle. Fixed: icons in the side panel lists (Member of and others) sat left of the middle of their box, and the initials in a round picture were not in its middle.',
  ]],
  ['1.1.493', [
    'Sync: both lists are grids like every other list, with ticks, Actions, Group by, column choices, sorting and pages. The page now checks the domain for a sync to Entra ID and says what it found: Entra Connect (its server and tenant, with Sync all and Sync Microsoft 365), Entra Cloud Sync (which syncs by itself), or none, where only Sync DCs is offered.',
  ]],
  ['1.1.492', [
    'Lists: a list longer than 25 rows now comes a page at a time, with a pager under it: where you are, Rows per page (25, 50 or 100, one setting for every list), Previous, the page numbers and Next. A list no longer scrolls inside its card, so the page has the one scroll bar and what is under a list is a short scroll away. The tick in the heading selects the page shown, and Export still exports the whole view.',
  ]],
  ['1.1.491', [
    'Network: the card over the list is one line until a scan runs: Scan now, when it last scanned, and Show ranges, which opens a strip for every range and is remembered. While a scan runs with the strips shut, the range being pinged shows by itself with the beam, and a dot for each range says how far the scan has got.',
  ]],
  ['1.1.490', [
    'Network: a device under the pointer keeps its colour, on the strip and on the Map. Before, it turned as dark as the page.',
  ]],
  ['1.1.489', [
    'Settings, Network: redone. The ranges are a grid, and selecting a row opens it for editing. Add range and Edit are one window that checks the range as you type. The new-device alert has a section of its own, Reset Network moved from the Network page to a Danger zone here, and the Wiki has a new article, How a network scan works. Fixed: on Network, the New badge of a new device in the list was drawn as the flag over the strip.',
  ]],
  ['1.1.488', [
    'Network: Reset, next to the gear on the strips card. After asking, it removes every discovered device, so the next scan finds them all again and marks none as new. Computers on Devices, their clients, the ranges and the schedule are not changed.',
  ]],
  ['1.1.487', [
    'Network: a new scan animation. A bright beam runs along the strip to where the ping has got to, with a line filling behind it. A device jumps up in its colour as it answers and sharpens when it is identified, a new one says New, and one wave runs across the strip at the end. The scan now pings one address after another at a steady pace, so the beam is where the ping really is; a small range can take a couple of seconds longer.',
  ]],
  ['1.1.486', [
    'Opening screen: it is back to the flask window from before 1.1.485, listing each read with what came back as the console opens. Settings, Appearance, Opening screen calls it With each read again.',
  ]],
  ['1.1.485', [
    'Opening screen: it is now the sign-in card. A ring round your initial and a line round the button fill as the console opens, the button says what is loading, and the card says where you signed in. Settings, Appearance, Opening screen calls it Sign-in card.']],
  ['1.1.484', [
    'Links: Hide on a card takes effect at once. Before, nothing happened until the server answered, which could take a while; if the server refuses, the link comes back and says why.']],
  ['1.1.483', [
    'Notifications: Discord channels show the real Discord logo, sized to its tile, in the channel list, Add channel, Send to and its chips.']],
  ['1.1.482', [
    'Settings, Notifications: the channels are a grid. Each row has the channel, its type, what uses it, when it last sent and whether it works. Select a row to see it on the right, or tick several to test or delete them together.',
    'Alerts: the Kind column on the Where alerts go tab is now Type, as in the other lists.']],
  ['1.1.481', [
    'Alerts: Send to is a list you tick. An alert is sent to the notification channels selected for it: in New alert, in its side panel and in Alert me. The alerts you already have keep sending where they sent.',
    'Alerts: a notification channel can get every alert of a severity. On the Where alerts go tab each channel has a list: only the alerts it is selected for, every Critical alert, every Warning and Critical alert, or every alert. The same tab adds and changes channels.',
    'Alerts: New alert is one screen. What can happen is listed down the left, and the one selected has its settings in rows at the right.']],
  ['1.1.480', [
    'Overview: the thin bright line around the banner on a window that is not full width is gone. The sky was showing under the banner border.']],
  ['1.1.479', [
    'Alerts: alert types are changed and added on the Alerts page. The Where alerts go tab lists each alert type with what it does: how long it waits, its reminders, the recovery alert and where it sends. Select one to change or delete it, or select New alert type. Before, this was only in Settings.',
    'Alerts: deleting an alert type no longer leaves an alert sent to nobody. An alert that only went through the deleted type now goes through the default one.']],
  ['1.1.478', [
    'Alerts: the table has the same filter bar as the other lists. Search it, filter by Severity, Send to or State, add more filters, and save a filter to load again later. Each tab keeps its own filter.']],
  ['1.1.477', [
    'Alerts: the areas are listed down the left of the table, in the same sections as the sidebar. Select one to see only its alerts, on Rules and on Everything that can happen.',
    'Alerts: New alert opens on the area you are in, and each thing says what it watches under its name. Type a word to search every area.']],
  ['1.1.476', [
    'Admin portals: each portal shows the icon of its own site where the site has one. Rabbid Lab asks each site in the catalogue for it the first time Admin portals is opened, keeps it, and asks again after 30 days. Sites that give none, or only the plain Microsoft mark, keep their letter.',
    'Admin portals: the star and In your links are removed. To add portals to Links, tick them and select Actions, then Add from the catalogue.']],
  ['1.1.475', [
    'Updates: only people who can install updates are told when one is available. Updates in the top bar, Check for updates on Overview and Updates in Settings no longer show for anyone else. Everyone still sees the progress while an update installs.',
    'Sign-in page: a new version is mentioned only when it can be installed from there.']],
  ['1.1.474', [
    'Links: the groups are now listed down the left of Your links, as on Admin portals. Select one to show only its links. It is the same filter as the Group chip.',
    'Links: Select, at the end of the tabs line, ticks several links to change at once: who sees them, their group, whether they are watched, hide or delete. Most changes can be undone from the toast.']],
  ['1.1.473', [
    'Links: more room between the filter bar and the first group.']],
  ['1.1.472', [
    'Links: each link in the Tiles view is now a card. It says Up or Down in words and shows its address, a Watched tag and how fast it answered.',
    'Links: Add a link, New group, Hidden, the views and the gear are now at the end of the tabs line, and only on Your links. The banner no longer has its strip of numbers. They are in the line under the page name.',
    'Links: Refresh icons is now in the gear menu.']],
  ['1.1.471', [
    'On a narrow window the banner no longer zooms out, so the picture is no longer hidden behind its numbers and buttons.',
    'Where the banner zooms out, rain, snow and a grey sky now reach all the way to its top.']],
  ['1.1.470', [
    'On a window that is not full width, the banner zooms out instead of cutting in close: the lake keeps its middle in view, with more sky and stars above it.',
    'Rain and cloud grey the sky only. The hills, the trees and the lake keep their own colours.']],
  ['1.1.469', [
    'On a wide window that is not full width, a bare hill no longer shows at the bottom left of the banner. The lake stays open across the middle at every width.']],
  ['1.1.468', [
    'New trees on every banner, placed by hand: pines on the far hills and the far shore, big ones in both front corners, and nothing in the middle.',
    'The monster hides behind two big pines and two clumps of his own.',
    'Every pine stands on its ground, and in wind each big pine leans from its own foot.']],
  ['1.1.467', [
    'Banners are drawn once as pictures at your screen resolution, and only the twinkling stars and the moonlight on the water are drawn again as they move. It looks the same; add ?bake=off to the address to compare.',
    'The far shore has a few fewer small pines.']],
  ['1.1.466', [
    'The Tools tab has Files: the folders as a tree beside the list. Download, upload, new folder, rename and delete, each recorded in the activity log.',
    'The Tools tab has Registry: the keys as a tree beside the values. A value opens in a window made for its type, and every change has Undo in its toast. SAM and SECURITY are never opened.',
    'The Tools tab has Drives: each drive with its kind, file system, BitLocker and free space, and the mapped drives of whoever is signed in. Free up space, Check for errors and Eject run as jobs.',
    'The Tools tab has Screenshot: a picture of the screen of whoever is signed in. They see a note that IT took one.',
    'Each is its own permission, follows the computer tiers, and needs client 1.1.466.']],
  ['1.1.465', [
    'Rabbid Lab Dev no longer installs the same update over and over. 1.1.463 and 1.1.464 were built as test builds by mistake, so each one kept offering itself again.']],
  ['1.1.464', [
    'Switching between computers no longer makes the panel jump. A tab count with no number keeps its place as a faint dash, and the panel keeps room for its scroll bar.']],
  ['1.1.463', [
    'The tier in the Devices list is plain words now, not a box. Its arrow shows on the row you point at, and a click still opens the menu.',
    'The tabs on a computer no longer jump around as it opens. Each count shows a grey pill until it is read, and a count of 0 shows as a faint 0.']],
  ['1.1.462', [
    'The Tools tab has an Event log: the newest events from the System, Application and Security logs, filtered by log, level and time. A row opens to show the whole message. It is its own permission (View the event log).',
    'The command line has a tab for SYSTEM and one for each person signed in, so a command can run as them. Each tab keeps its own folder and history, and the activity log says who a command ran as.',
    'Processes and Services have a tick on each row and one menu button at its end. Tick several and use Actions in the bar to end, start, stop or restart them together.',
    'The Event log and running a command as a signed-in person need client 1.1.462.']],
  ['1.1.461', [
    'The Tools tab has a command line. It runs one PowerShell command at a time on the computer as SYSTEM and shows what it wrote. cd carries over to the next command, and Up brings back what you typed.',
    'It is its own permission (Use the command line), follows the computer tiers, and asks you to confirm who you are. Every command is in the activity log, word for word.',
    'A command is stopped after 30 seconds. The command line needs client 1.1.461.']],
  ['1.1.460', [
    'A computer has a Tools tab. Processes shows what is running now, with End, and Services has Start, Stop and Restart. The lists stay live while the tab is open.',
    'Each tool is its own permission (View and end processes, Manage services), follows the computer tiers, and asks you to confirm who you are before it changes anything. Every change is in the activity log.',
    'The tools need client 1.1.460. Clients update by themselves.']],
  ['1.1.459', [
    'Computers are in tiers. A Windows Server starts in tier 0 and every other computer in tier 2, and a role works on computers in its own tier and the tiers below it. Scripts, actions, installs, WMI queries, local accounts and uninstalling all follow it.',
    'Change tier in the Actions menu, the Tier card on a computer and the tier in the list put a computer in another tier, with an optional reason. It takes the new Change computer tiers permission.',
    'A computer above your roles shows View only in place of Actions. Workflows run only on computers in the tiers of whoever saved them.']],
  ['1.1.458', [
    'The client window shows the domain the computer is joined to, on the This computer card. Copy for IT copies it too.']],
  ['1.1.457', [
    'The client window is one page, with no tabs. The right side has two cards under the computer name: This computer, and Client.',
    'Ask IT for help is a button in the left panel, under Check in now, with how to reach IT under it.',
    'The Client card shows the server address. The server version is still never shown.',
    'Copy for IT copies both cards, with the computer name, the signed-in user and the Windows version.']],
  ['1.1.456', [
    'The client no longer shows a notification after Check in now succeeds. The button shows a tick and the window says when it checked in. A check-in that fails still shows one.']],
  ['1.1.455', [
    'The client window has two tabs. Details is about the computer: how to reach IT, and the computer itself. Client lists the client: its status, version, client ID, when it was first installed, when it last updated, when its service started and its last check-in.',
    'Copy for IT copies both tabs.',
    'Devices: the side panel of a computer shows its client ID, the same one the client window shows.',
    'The window still never shows the server address or the server version.']],
  ['1.1.454', [
    'Sign-in: a username typed with a domain signs in to that domain, as in Windows. LAB\\name or name@lab.example.com switches the page to that domain, and the line under the button says where you are signing in. Only domains that accounts can sign in from are followed.',
    '.\\name and SERVER\\name sign in with a local account from either form. The box keeps what you typed.',
    'Clear the domain from the name and the page goes back to where it was. A name typed this way does not change where the page opens next time.']],
  ['1.1.453', [
    'Devices: the side panel of a computer has a new Activity tab. It lists what happened on that computer under a heading for each day: tasks and how they ended, client updates, software changes, going offline and coming back, and help requests, each with who or what did it.',
    'Filter the Activity tab by typing in the box, by date and by kind. Under Date, pick a range, or type a number of days or two dates.',
    'Activity is kept for 180 days. It starts with this version: nothing from before is listed.',
    'The client window no longer has an Activity tab. What the client did on a computer is shown only in the console. The client keeps its own log where only administrators can read it.',
    'On Overview, the Back link no longer overlaps the banner text.']],
  ['1.1.452', [
    'Banner text is now white at every time of day, on Overview and on every other page, with a soft dark shade behind it. By day it was dark and hard to read on the trees.',
    'The client window: Activity now has a heading for each day (Today, Yesterday, then the date) and scrolls, so every entry can be read. Before, only the newest few fit in the window.']],
  ['1.1.451', [
    'The Overview banner now has one line of text: the lab name at the left, and the date, the time and the weather at the right. Click the weather to see the next hours. Click the time to open the banner settings.',
    'Settings, Banner has a new Overview text section. Text position puts the line at the top or the bottom of the banner. Quote of the day shows or hides a daily quote, taken from the kind set for the sign-in page.',
    'The client no longer shows placeholder text such as System Product Name or System Serial Number for a computer built from parts. It shows the motherboard model and serial number instead.']],
  ['1.1.450', [
    'Before a client update is installed, the tray icon closes, and it opens again when the update is done. With the icon open, an update took about 45 seconds longer, the computer showed as offline for that time, and Windows marked the update as needing a restart.']],
  ['1.1.448', [
    'A client update now installs the new client before it removes the old one. If the update fails, Windows Installer rolls it back and the old client keeps running. Before, a failed update could leave a computer with no client.',
    'A release is not published if its client installer would update any other way.']],
  ['1.1.447', [
    'Devices, Deploy the client now lists every computer in the domain with its state: Installed, Pending approval, Install failed or Not installed. Select a computer and click Get install log to read why an install failed. It asks for an administrator login when it needs one and does not save it.',
    'Deploy the client also has Install on one computer: the installer download and the command for a silent install.',
    'The tray icon now always shows on computers installed by the deploy GPO, including ones already installed. Only the Group Policy template can hide it.',
    'The client window now says why it cannot reach the server, such as a certificate that does not match, a server name that was not found, or a timeout.',
    'The join command asks Windows for administrator rights when it needs them, and shows a message if it cannot finish.',
    'The client removes the install tasks that the deploy GPO leaves in Task Scheduler on Windows Server 2016.']],
  ['1.1.446', [
    'Fixed: a computer that installed the client from the deploy GPO could not connect when the GPO used an added console address. The GPO gave computers the fingerprint of the wrong certificate; it now gives the fingerprint of the key, which is right at every address.',
    'Fixed: on Windows Server 2016, a computer where the GPO install failed never tried again, because the install task from the first try was still registered. Each deployment now has an install task of its own.',
    'After you install this version, click Deploy again under Devices, Deploy the client.']],
  ['1.1.445', [
    'Fixed: the 1.1.444 client update removed the client from computers that already had it. Its installer held a program file marked version 0.0.0, so Windows Installer removed the old client and did not install the new one. This version installs correctly, including on a computer that 1.1.444 left without the client.',
    'To put the client back: update this server to 1.1.445, then click Deploy again under Devices, Deploy the client. Each computer installs it at its next Group Policy refresh and keeps its entry under Computers. Or run the installer from Settings, Devices, Install the client on the computer.',
    'The release build now reads the client installer back and stops if the client inside has the wrong version, before anything is published.']],
  ['1.1.444', [
    'Fixed: the client now installs on Windows Server 2016. It needed .NET Framework 4.7.2 and Server 2016 ships with 4.6.2, so the service did not start and the install failed with error 1920. The client now runs on .NET Framework 4.6.2 or later.',
    'The client installer checks the .NET Framework version first. On a computer where it is too old, the install log says so.',
    'After you install this version, click Deploy again under Devices, Deploy the client. A computer where the install failed only tries again when the GPO changes.']],
  ['1.1.443', [
    'Settings, Banner: each monster is now one line, with a drop-down for how often it appears and four buttons for the times of day. Point at a button to see which time of day it is.',
    'Every monster now starts on Rarely. If you changed the monster settings before, click Reset to get the new defaults.',
    'The Banner page is reworded in plain English, and Reset shows a message when it is done.',
    'Fixed: the Reset button on Monsters, and on Style in Appearance, had a line down its left edge and square corners on that side.']],
  ['1.1.442', [
    'Cleanup behind the pages, with nothing meant to look or work differently: the small parts that many pages draw the same way are written once and shared, lists share one piece of code for their tick boxes, and unused code and styles are gone.',
    'Fixed: on Local admins, cancelling a change that asks you to confirm no longer shows The operation failed.',
    'Counts of 1,000 or more in Group Policy, Portals, Roles and Sync show a thousands separator, as the other pages do.']],
  ['1.1.441', [
    'Fixed: on Links and Sensors the list under the banner ran to the very edge of the sidebar. It starts and ends where the banner does again, as it did before 1.1.433.']],
  ['1.1.440', [
    'With Follow the clock, the banner now goes by the real sunrise and sunset for the date where the lab is, from its ZIP code, or by the time zone of the computer when no ZIP code is set. Dusk was 5:00 to 7:30 PM all year, so in winter the banner stayed light long after dark.']],
  ['1.1.439', [
    'The client downloaded from the console already knows its server: run it and the computer shows up in Devices. Keep the name of the file as it is, because the address of the server is in it.',
    'Connect this computer links are gone. No link or web page can start the client, connect a computer or move it to another server.']],
  ['1.1.438', [
    'Settings has a Banner page: the sky for dark mode and light mode, holidays and the weather, which were only in the window that opens from the banner.',
    'The monsters have options there: how often Nessie, Sasquatch, the yeti and Santa each come (Never, Rarely, Sometimes or Often) and at which times of day. Nessie now comes rarely unless you change it.']],
  ['1.1.437', [
    'The Windows client now connects only over https. A computer set to an http address stops talking to it and says so, Connect refuses http addresses, and Deploy the client needs the https address of the server.',
    'A Connect this computer link now only connects a computer that has no server yet. A link can no longer move a connected computer to another server or give it another fingerprint.',
    'Scripts left in the client folder by a crash or a power cut are deleted when its service starts, and the client that ships no longer reads its server or its folder from environment variables.']],
  ['1.1.436', [
    'After the Windows client hangs up on a program that said nothing, its service no longer leaves an error behind.']],
  ['1.1.435', [
    'The Windows client never follows a link, and never uses a folder, that another account put where its own data folder goes. It moves that aside and makes its own, and the installer no longer sets permissions there.',
    'A program that connected to the client and then said nothing could block Check in now and Ask IT for help for everyone on that computer. The client now hangs up on it after 20 seconds, and its window sends requests only to the real service.',
    'The Connect and uninstall code windows no longer name the server. The log of a client update, the errors the client has still to report and the Group Policy results it reads are now open to administrators only.']],
  ['1.1.434', [
    'The Overview banner shows the time and the date in large figures, with the weather where the lab is beside them: the temperature, what the sky is doing, the place and the wind. Under them are the next five hours, and then the name of the lab.',
    'The time and the weather open the banner sky window. The chip at the top right is gone, and so are the headline and the paragraph under it.',
    'The next five hours come from the hourly forecast of the US National Weather Service, read once an hour for the same place as the reading. With no ZIP code set, or the weather turned off, the banner shows the time and the name of the lab.']],
  ['1.1.433', [
    'Overview has a dashboard under its banner: cards for the newest versions, this machine, sensors, links, devices, alerts, activity and the network. Each shows only what your roles show, and keeps up to date while the page is open.',
    'Edit dashboard lets you arrange it. Drag a card and the others move out of its way, set its size with the four pictures in its head, give it a name of your own, or hide it. Add a card brings back the ones that are not showing.',
    'Your arrangement is kept on the server, so it follows you to any browser.',
    'News and Changelog and This machine are cards on the dashboard now.']],
  ['1.1.432', [
    'The banner had a gap one pixel wide down its left edge on a wide window, where the sky and the lake showed through. The hills and the trees reach the edge now.']],
  ['1.1.431', [
    'When the window is resized, the banner is drawn for the new width at once. The trees at its left edge no longer show in the wrong place for a moment and then jump.']],
  ['1.1.430', [
    'The chip on the Overview banner shows the time without Night, Dawn, Day or Dusk before it.']],
  ['1.1.429', [
    'The banner uses about half as much of the processor on a clear night, and under a third as much by day, under cloud and in fog. Stars, the moonlight on the water, clouds, fog and the monsters are stepped on one slow timer. Each used to make the whole banner redraw for every frame of the screen.',
    'Lightning, the Halloween bats and the pines Sasquatch shakes are small pieces of their own now. The page no longer draws the banner again for them.',
    'Nothing on a banner runs while it is scrolled out of the window, or while a solid colour is shown.',
    'The moving background on the sign-in page no longer wakes the page for every frame of a fast screen.',
    'The Links and Sensors dots in the sidebar are not asked for while the tab is behind another.']],
  ['1.1.428', [
    'Sign-in alerts count real sign-ins only. A ticket Windows renews by itself for someone already signed in was shown as a sign-in, and set off alerts such as Sign-in outside usual hours.',
    'One sign-in shows once, not once for each ticket it asked for.',
    'The banner shows only as much cloud as the weather station reports. Rain, snow and storms no longer bring clouds of their own.',
    'On Alerts and Connected apps the buttons no longer sit right against the tabs.']],
  ['1.1.427', [
    'The Christmas banner starts on December 1, not the day after Thanksgiving.']],
  ['1.1.426', [
    'The banner uses less of the processor, about a third less in rain and thunderstorms. Rain and snow are drawn as a few shapes each, not one for every streak and flake.',
    'Fixed: leaving Overview while Nessie was up left her drawing running in the background for good, and she never came back.',
    'Nothing on a banner runs while it cannot be seen. With another page open or the tab behind another, the monsters wait, storms hold their lightning, and the weather is not asked for.',
    'Fixed memory that grew each time a wide window was resized, and each time the monsters were laid again.']],
  ['1.1.425', [
    'The client window comes back exactly where it was after an update, also on a second screen set to another scale.']],
  ['1.1.424', [
    'The sun and the moon set and rise. When night turns to day, or day to night, the one in the sky sinks behind the far hills, the sky turns, and the other comes up. The sun stands low over the hills at dawn and dusk and high by day.',
    'The banner sky window has two colour choices in eight colours: Colour draws the banner in shades of one colour, and Solid shows one solid colour in place of the drawing, with nothing moving.',
    'In wind the pines lean and bend in gusts.',
    'Lightning races down from the clouds before the strike flashes.',
    'The monster has a new build, upright and broad with shaggy fur, and he and the yeti stride along the shore.',
    'Clouds keep clear of the sun wherever it stands, and fade to their new places when it moves.',
    'The client window comes back by itself after the client updates, in the same place and on the same tab. An update used to close it and leave only the tray icon.']],
  ['1.1.423', [
    'The banner can show the weather where the lab is. In the banner sky window, under Weather, choose Current weather and enter the ZIP code of the lab (United States only). It draws clouds from none to overcast, rain from light to heavy, thunderstorms with lightning, snow, ice, wind and fog, and the chip shows the reading. The server reads it from the US National Weather Service every 15 minutes, and only the middle of the ZIP code area is sent. Each person can turn it off for themselves.',
    'The yeti comes out in place of Sasquatch while it snows.',
    'The pines in the middle of a wide banner stand on a hill that is wooded all over, so no bare ground shows under them in snow.',
    'Add ?weather=rain,heavy,most to the address to see any weather on any day: the kind (clear, rain, storm, snow, ice, wind or fog), how hard (light, mid or heavy) and how much cloud (none, few, half, most or over).']],
  ['1.1.422', [
    'Fixed the banner sky window: the colour swatches and Done did nothing. The page behind the window is no longer blurred, so the banner can be seen changing as you pick.']],
  ['1.1.421', [
    'The banner has its own settings. Click the chip at the top right of the Overview banner, or Settings, Appearance, Banner sky: for dark mode and for light mode pick the time of day by the clock, one time of day for good, or a plain colour, and turn the holidays on or off. It is kept for you in this browser, as the theme is.']],
  ['1.1.420', [
    'The banners move smoothly on fast screens and use far less of the processor: the stars, the moonlight on the water, the shooting star, the Christmas lights and snow, the monster and Nessie are each moved by the graphics card, no longer redrawn many times a second.',
    'On a wide window the left of the banner is land of its own, no longer the right half flipped over: the hills, far trees and shore carry on, with big pines at both edges of the window and in the middle on a wooded hill.']],
  ['1.1.419', [
    'Nessie stops to watch when the monster bolts along the far shore, her head following him and her neck swaying slowly until he’s in the pines again. Her eyes are small and pale now, up near her snout.']],
  ['1.1.418', [
    'Nessie has a new look: a thick neck arching over, a pronounced horned head and spines down her back, eyes that catch the light, and she’s smaller. She glides, turns her head to look at us and back over her shoulder, dips her head into the water, and dives head first.']],
  ['1.1.417', [
    'The banner follows the clock: dawn, the day with the sun, dusk, then night, the same in dark and light mode, with dark words by day. Overview’s banner shows the time of day at the top right.']],
  ['1.1.416', [
    'Each monster moves its own way: Sasquatch lopes, Santa runs in a jolly jog with his arms pumping, and the yeti walks, heel to toe, from one clump of pines to the next.']],
  ['1.1.415', [
    'The monster on Overview’s banner is shaggy now, in long fur that trails behind him, and moves in a long lope with knees and elbows, his body level; Santa lopes the same way in his suit. He stands still while he hides.']],
  ['1.1.414', [
    'Overview’s banner has its monsters: Sasquatch is always on the far shore hiding in the pines, which rustle and shake as he bursts out and runs to another clump, and now and then Nessie rises out of the lake, swims across and dives with her neck bending like a snake’s.',
    'From the day after Thanksgiving to December 26 the banner turns to Christmas: snow on the shore and the ground and falling, dark pines with coloured lights on the big ones and on the pines he hides behind, and Santa running between them. Add ?banner=christmas to the address to see it on any day.',
    'The Use at your own risk notice no longer opens on every visit: each account accepts it once, and everyone again only when its wording changes, with the changed sections marked. Another account signing in on the same computer gets it after its password.']],
  ['1.1.413', [
    'From October 15 to 31 the banner turns to Halloween: a purple night, an orange moon and mist, and three tiny bats flitting past the moon. Add ?banner=halloween to the address to see it on any day.']],
  ['1.1.412', [
    'The client’s panel ends with Uninstall and the version: no Today numbers, since Activity shows every success and failure.',
    'Setup has the client’s look: near black with the purple accent, the steps down a panel at the left ticking off as you go, and the client’s ring filling while it installs.']],
  ['1.1.411', [
    'The client’s Activity reads like a log: Check-in successful, Inventory updated, Client updated, Task completed and Task failed, each with one plain line and no counts, versions or timings.']],
  ['1.1.410', [
    'Each computer checks in every 5 minutes instead of every minute, and keeps a connection open in between, so it still shows online and jobs still start at once.',
    'The inventory goes once a day and after a job runs, as Datto does, and whole only when something changed; disk space comes with every check-in, so disk alerts never wait. Windows Update and Group Policy are read once a day.',
    'The client’s ring counts down the 5 minutes as 4:59, and Check in now shows three pulsing dots while it checks in, then a tick.',
    'Ask IT for help opens at once: each screen’s place says Taking the picture… until its picture comes in, the screens are named by where they are, and a picture left out leaves a + for that screen again or a picture from the computer.']],
  ['1.1.409', [
    'Ask IT for help in the client reaches the server: since 1.1.405 the server turned the request away, and a lab’s own icon never reached the client either.',
    'The moonlight on the lake is back as it was in 1.1.407.']],
  ['1.1.408', [
    'Nothing glows on the water under the moon any more: the moon’s shafts of light stop at the far shore, the sheen on the water is gone, and its light on the lake is a thin shimmer just under the far shore, well clear of the strip.']],
  ['1.1.407', [
    'On every banner the lake is darker and calmer: no lines across the water, a fainter reflection of the far shore, and the moon’s light fades out well before the strip under it.',
    'The cloud under the moon is gone.']],
  ['1.1.406', [
    'Check in now and Ask IT for help in the client reach the client’s service; in 1.1.405 both said the service wasn’t answering.',
    'The client’s window and Ask IT for help redraw at the right size when dragged to a screen with another scale, such as from a 1440p screen to a 4K one, and never open bigger than the screen.',
    'Ask IT for help opens once, in the middle of the client’s window with the cursor in Title, and the client’s window no longer disappears while the pictures of the screens are taken.',
    'More detail in Ask IT for help shows a dark scroll bar only once there’s more than fits.']],
  ['1.1.405', [
    'The client’s window is new: the state at the left with a ring that counts down to the next check-in and Check in now, and at the right Details and Activity, dark or light as Windows is.',
    'The client wears the lab’s own name, icon and accent from Settings, Appearance, and shows nothing about the server: no address, no version, no admin’s or script’s name.',
    'Ask IT for help in the client sends IT a title, what’s wrong and a picture of every screen, through the notifications picked under Settings, Help requests.',
    'The client’s notifications and tray menu are in its own look, and the tray menu no longer opens Rabbid Lab in the browser.']],
  ['1.1.404', [
    'The shooting star on every banner is twice as fast, and each time it comes it starts somewhere new in the sky, at its own angle, never where it last was.']],
  ['1.1.403', [
    'On every banner, about one pine in seven on the far hills and along the far shore stands about twice as tall, so the treeline is no longer one even row.']],
  ['1.1.402', [
    'Every window, such as Add a link, has the same look as the sign-in card: the same darkness, glass and opacity, and it changes when the sign-in card does.',
    'Settings, Appearance has Same as the sign-in card for windows, which is now what windows start with.']],
  ['1.1.401', [
    'The moonlight on the water is softer: half as many strokes, a little blurred, with no sharp copy on top.',
    'The DEV tag is in the accent colour, purple by default, in place of yellow.']],
  ['1.1.400', [
    'Every banner has the same night scene: the other pages show the Overview drawing redrawn for their height, with the same hills, moon and lake in the same places.',
    'The light from the moon on the water is softer, and the strip along the foot of each banner is solid, so no light shows through it.',
    'Overview has one cloud, right under the moon.',
    'New installs start with a purple accent. Purple is one of the accent colours to pick from, and Amber is gone from the list.']],
  ['1.1.399', [
    'Every page lines up with the edges of its banner: the tabs, filters and lists start and end where the banner does. With Layout set to Centered, the banner is the width of the page column.',
    'The buttons on the banner strip are smaller and quieter. The main one, such as Add a link, is its words with an accent icon, and the rest are icons with a hint, with a thin line between each group.',
    'On a very wide window the banners show more hills instead of zooming in, so the moon stays where it is.',
    'The smaller banners have one cloud, right under the moon.']],
  ['1.1.398', [
    'Links, Sensors, Devices, Network, Active Directory, Group Policy and the other pages have a smaller version of the Overview banner: the same night scene with the moon, hills, trees and lake, the title at the bottom left, and the same strip along the foot with the numbers.',
    'The buttons that were in the bar under the banner, such as Add a link, New and View, are at the right end of that strip now.',
    'When a link or a sensor is down, the line under the title says why, in place of the card on the right.',
    'The haze around the moon and the clouds are fainter on every banner.']],
  ['1.1.397', [
    'The glow around the moon on the Overview banner is much fainter.']],
  ['1.1.396', [
    'Pointing at a toast and away again no longer makes its time line jump back or forward. The line holds while you point at it and carries on from there.']],
  ['1.1.395', [
    'The flask in the update window and on the opening screen is a little smaller.']],
  ['1.1.394', [
    'The moon on the Overview banner is softer: no outline, and faint patches instead of dark spots.']],
  ['1.1.393', [
    'Overview has a new banner: hills and a lake under the moon, drawn in the accent colour, with the headline at the bottom left and a strip along the foot with the version, uptime and sensors up.',
    'Check for updates turns into Install in the same place, and Install opens the update window. Nothing on the banner moves when an update comes in.']],
  ['1.1.392', [
    'The Use at your own risk notice says Rabbid Lab is for Active Directory domains of any size, from small to large. Its wording changed, so each account is asked to accept it once more.']],
  ['1.1.391', [
    'Signing in no longer drops the card. It shrinks a little as it fades, as the Where you sign in window does, and the opening window pops in the same way.',
    'The step for the code from your authenticator app pops in where the form was.',
    'The lists under Domain and Domain controller on the sign-in page are a little darker.']],
  ['1.1.390', [
    'The lists under Domain and Domain controller on the sign-in page are a touch darker.']],
  ['1.1.389', [
    'The lists under Domain and Domain controller on the sign-in page open as a panel of their own a little under the box instead of joined to it, and are a shade lighter.']],
  ['1.1.388', [
    'The icon above Welcome back on the sign-in page is a flat disc in the accent colour, a little bigger, without the second ring round it.']],
  ['1.1.387', [
    'The Where you sign in window on the sign-in page pops in where it is instead of sliding in.',
    'It keeps the look of the card, with the same opacity, darkness and blur, instead of turning solid.',
    'The sign-in form sits a few pixels lower, so the room over the ring round the icon and the room under the last link are the same.']],
  ['1.1.386', [
    'On the sign-in page, Change now slides a Where you sign in window in over the form, with the Domain and Domain controller boxes in it. What you pick is used at once, and Back to sign in closes it.',
    'A domain can be typed there as well as picked. Sign-in still takes only the domain that is set up, the rest of its forest and the domains it trusts, and says why when a domain is refused.',
    'The sign-in card sits in the middle of the window whatever its height, and the form sits in the middle of its side of the card.',
    'The lists under Domain and Domain controller are joined to their box, with one line a row and a tick on the one in use.']],
  ['1.1.385', [
    'The Use at your own risk notice no longer opens as a second window over a dimmed page. The sign-in card turns into it, in the same place and the same size.',
    'The sections of the notice are listed beside it and tick off as you read them, with the one you are reading in white. Select a section to go to it.',
    'Opening the notice again after Decline starts it unticked, so the tick and Continue always agree.']],
  ['1.1.384', [
    'On the sign-in page the name of each box now moves up onto the top line of the box when you click in it or type, so it no longer sits crammed against what you type. The boxes stay the same height.',
    'Black glass, the style of the sign-in card, has more blur and a slightly brighter edge.']],
  ['1.1.383', [
    'New card style for the sign-in page, Black glass: black glass that shows the background through, lightly blurred. It is the card style now, at 52% opacity. A lab that already picked a card style in Settings, Appearance keeps its own.',
    'The lists under Domain and Domain controller on the sign-in page take the colour of the card, and their arrow turns over while the list is open.',
    'Black glass is also in Settings, Appearance for the whole app, windows, the side panel, menus and toasts.',
    'The Use at your own risk notice says more plainly that Rabbid Lab works on your live environment. Its wording changed, so each account is asked to accept it once more.']],
  ['1.1.382', [
    'New Connected apps page, in its own part of the sidebar. Connect an app (SCIM 2.0, Google Workspace, or any other app through your own PowerShell scripts) and Rabbid Lab reads its accounts, groups and roles and matches each account to an Active Directory user.',
    'Access rules give the members of an Active Directory group one or several groups and roles in each app, and make an account for anyone who has none. Review changes lists every difference first. Nothing is taken away unless you apply it.',
    'Two new permissions, View connected apps and Manage connected apps, and two alerts: a connected app stops syncing, and someone gets a role by hand in an app.']],
  ['1.1.381', [
    'Users have a Given by Rabbid Lab tab: the account Rabbid Lab created and each group it added, with who and when. Groups with no record are listed under Found, and what was removed again under Taken back.',
    'New Lifecycle page under Automation. It lists workflow runs saved for a date, offboardings with their stages, and accounts that expire in the next 14 days.',
    'A workflow can run on a date: in Run, select On a date. New user on the Lifecycle page does this for a workflow that creates a user. A saved run can be run now or cancelled.']],
  ['1.1.380', [
    'Service account: the set-up window is new. Pick Delegated (svc-rabbidlab, with permissions only in the OUs you select) or Domain admin (svc-rabbidlab-admin, or a domain admin you already have). It answers the usual questions about the account, and Test sign-in checks the sign-in before anything is created.',
    'The server tests the service account every 15 minutes. If sign-in fails, Active Directory pages go read-only, the alert Service account stopped working is sent, and Settings, Active Directory has the fix: Repair, Unlock and test, Enable and test, or Update password.',
    'Settings, Active Directory also has Test, Change to switch between the two types, and Change now for the svc-rabbidlab-admin password, which Rabbid Lab changes every 30 days.']],
  ['1.1.379', [
    'Rabbid Lab Dev only: Skip MFA this time works on every computer, not just the server, while Settings, Developer, Skip MFA is on. The release always requires the code.']],
  ['1.1.378', [
    'Microsoft cloud: Entra ID, Exchange, Microsoft 365 and Azure each have a page laid out like Active Directory. Connect signs in once with a Global Administrator account at Microsoft; Rabbid Lab then makes its own app registration with a certificate and signs in as that app. The admin’s sign-in is never kept.',
    'Lists in this version: users, groups, devices and admin roles; mailboxes, distribution lists, contacts, mail flow rules and quarantine; licences; Azure virtual machines and subscriptions. Two new permissions, View Microsoft cloud and Connect Microsoft cloud.']],
  ['1.1.377', [
    'Computers reconnect by themselves when the server’s certificate changes. The server now has an identity key of its own, each check-in hands the client its public half, and a new certificate key is taken only when that identity signs it.',
    'The opening screen matches the sign-in card’s style and glass opacity. Appearance, Opening screen has Same as the sign-in card, which is the default.']],
  ['1.1.376', [
    'Roles and people has four tabs: Roles, Assignments, People and Local accounts. Roles lists every role by tier, with what it can and can’t do and how many people it reaches.',
    'A role opens in the side panel with Can and Can’t. Edit turns its permissions on or off in place, then Save changes. Its assignments, and its name, tier and colour, are on their own tabs there.',
    'People and Local accounts list everyone who can sign in, with their roles, highest tier and MFA.']],
  ['1.1.375', [
    'Links has a second tab, Admin portals: 116 admin sites for Microsoft 365, Azure, Apple and Google, laid out like Active Directory. The star adds one to your links.',
    'The arrow beside Add a link has Add from the catalogue, to add several portals at once to a group, for everyone, for a role or only for you.',
    'Each link is for everyone, for people with a role, or only for you. Links only you see stay with your account, and adding them takes the new Add links only you see permission.',
    'The eye on a link hides it from your own page, and Hidden brings hidden links back. Everyone else still sees them.']],
  ['1.1.374', [
    'The sign-in page no longer jumps while you type with Caps Lock on. Caps Lock is on now shows inside the password box, beside the eye.']],
  ['1.1.373', [
    'Updating no longer cuts computers off. Setup made the console a new certificate key whenever the address of a Hyper-V, WSL or VPN adapter changed, and every computer running the client then refused to connect.',
    'Setup now leaves out virtual and VPN adapters, and when the certificate has to be made again it keeps the same key. Computers already cut off reconnect once Connect this computer is clicked on each one.']],
  ['1.1.372', [
    'Roles and people lists every assignment: who has which role, where in Active Directory it works, when it ends and who added it. People from groups shows everyone a group reaches.',
    'Roles sit in three tiers. A role can be changed or given only by someone in a higher tier, and the same goes for resetting the passwords and MFA of the people who have it.',
    'Give a role picks who, the role, the OUs it works in, an end date and a reason. Where a role works is now set on each assignment, not on the role.',
    'Roles are no longer dragged into order. Each role has its tier on its Name and tier tab.']],
  ['1.1.371', [
    'Settings, Alert rules lists every alert in one grid, grouped by area: the alert rules, the alerts from the Alerts page, and everything else that can happen. Each row has an alert type, or Don’t alert.',
    'Picking an alert type turns that alert on and sends it to that type’s notifications. Don’t alert turns it off. Ticked rows can be set together from Actions.',
    'Show narrows the list to what alerts, what is only logged, and what can’t be detected yet. Selecting a row opens its trigger, its alert type and a preview of the alert.',
    'The alert types sit above the list, each with how many alerts use it and where it sends. Alert rules that had their own notifications now use the alert type that sends to the same place.']],
  ['1.1.370', [
    'Roles and people is in Settings, under Server, next to Sign-in. It is no longer in the sidebar, and old links to it open it there.',
    'Hints no longer push a window sideways with a glass style on. Before, one hint in the Edit workflow window stretched it and left it scrolled off to one side.']],
  ['1.1.369', [
    'Workflows has its own page, under Automation in the sidebar, with its own banner: how many workflows there are, how many are enabled, and how many ran this week. It is no longer part of Active Directory.',
    'Ctrl+K finds it, and G then F goes to it.']],
  ['1.1.368', [
    'Devices that block ping and every port are found from this server’s ARP table as the sweep reaches them, so a scan no longer waits for them at the end.',
    'A device that is slow to answer gets 6 seconds, then is kept with what is known. A device seen before keeps its type, name and ports.',
    'If the scan is still asking a device anything, it says which one, such as Identifying 192.168.2.57.']],
  ['1.1.367', [
    'Network identifies each device as soon as the ping finds it, while the scan goes on, not in a second pass after the whole range is pinged. Only devices found in the ARP table are left to the end.',
    'The bar says how many devices are identified so far, such as 12 of 30 devices identified.']],
  ['1.1.366', [
    'Pinned columns stay put again when a list scrolls sideways, on every list. The console’s security policy was stopping them, so they scrolled away with the rest.']],
  ['1.1.365', [
    'Search from any page: press Ctrl+K or /, or select Search in the top bar. It finds pages, Active Directory users, groups and computers, devices, network devices, links, sensors, settings and actions such as Scan the network or Add a link.',
    'Arrows move, Enter opens, and Esc closes. What you opened last shows first next time.',
    'G then a letter goes straight to a page, such as G then U for Users. Change the letters in Settings, Keyboard shortcuts. They are kept for your account, so they work on any computer, and Reset puts the defaults back.']],
  ['1.1.364', [
    'Network scans no longer flash. While a range is pinged, what the ping hasn’t reached yet is dimmed, and a line moves along its strip to where it has got to.',
    'While devices are identified, those not done yet stay dimmed, the ones being asked breathe slowly, and each brightens once as it is done.']],
  ['1.1.363', [
    'Network shows each device in its type’s colour again, on the strips and the map. The console’s security policy was blocking the colours, so devices looked like free addresses.',
    'Free addresses are lighter on the strips and the map.',
    'While a scan runs, each address being pinged and each device being identified pulses until it is done, and identifying counts up, such as Identifying 12 of 30.']],
  ['1.1.362', [
    'Network has a small card above the list: Scan now on its bar, and each range as one thin strip of its addresses, coloured by what answered. The ping sweeps along each strip while it scans, and the row says which address it has got to.',
    'Point at a tick on a strip for what it is, and click it to open it. ↻ at the end of a range scans that range alone.',
    'List and Map stay on the list’s bar, and Map is still every address by its number.']],
  ['1.1.361', [
    'Network is a new page under Lab. Scan now pings every address on your ranges, as a network scanner does, and lists everything that answers with its name, IP and MAC address, vendor, ping and what kind of device it is, such as a router, printer, camera, phone or PC.',
    'Devices that block ping are still found through common ports and this server’s ARP table. What each one is comes from its open ports, DNS and NetBIOS names, MAC vendor, SNMP and the TTL of its reply.',
    'Map, beside List, shows every address of every range by its number, coloured by type. While a scan runs the ping sweeps across it, and each device comes in on the list and the map as it is found.',
    'Settings, Network has the ranges, how often to scan on its own and the SNMP community. To be told when a new device joins the network, turn on that alert in Alerts.']],
  ['1.1.360', [
    'Servers and PCs on On each computer now come from the Rabbid Lab client: it reads its own security settings and sends them with its inventory. Only computers with the client show, and they need no Remote Registry or open port 445.',
    'Domain controllers are still read over the network. A DC that also has the client is listed once, as a domain controller.',
    'Re-check reads the domain controllers again. Servers and PCs send a change within 30 minutes, and their settings at least every 6 hours.']],
  ['1.1.359', [
    'On each DC is now On each computer: member servers and PCs are read too, with views for All computers, Domain controllers, Servers and PCs. The numbers, the list and the side panel count the kind of computer whose view is open.',
    'Each setting is read only where it applies: LDAP signing, channel binding, the Print Spooler and LAPS for DSRM on domain controllers, and a new Windows LAPS setting on servers and PCs.',
    'A Current column shows what each setting is set to now: its value, or each value and on how many computers.',
    'Servers and PCs are read when they are enabled and signed in within 90 days. The line over the list says which ones could not be read and why, such as port 445 closed or the Remote Registry service stopped.']],
  ['1.1.358', [
    'Domain health has a second tab, On each DC: ten security settings read from every domain controller, such as SMB signing, SMBv1, LDAP signing and channel binding, the NTLM level, the Print Spooler, TLS 1.0 and 1.1, Kerberos encryption types, LAPS for DSRM and LLMNR.',
    'Each setting is one row with how many DCs are compliant and which are not, so the list is as wide with 90 DCs as with 2. A row opens every DC’s value, not compliant first, with Find, Group by site, and the GPO setting that fixes it.',
    'SMB signing and SMBv1 come from how each DC answers on port 445. The rest is read from each DC’s registry as the service account, which needs to be an administrator on the DCs, or the registry paths added to Network access: Remotely accessible registry paths and subpaths. Copy the paths gives the list.',
    'Re-check reads the DCs again, and they are read again by themselves every 6 hours.']],
  ['1.1.357', [
    'AD security alerts, read from the domain controllers’ Security logs: too many failed sign-ins, an account locked out, password spraying, a disabled or expired account signing in, sign-ins to many computers, a computer or hour an account doesn’t usually use, objects deleted, and someone added to a privileged group.',
    'They are in Alerts, Rules to start with, and change like any other alert. Every alert can have its own name, how often (so many times, or so many different accounts, addresses or computers, in so many minutes, for each of something) and conditions of your own, such as Changed by is not, or Hour is between 9-17.',
    'Edit is first on an alert’s panel and on a fired alert’s, and every row in Rules and Fired has a menu with Edit.',
    'Unusual sign-ins learn the computers and hours each account uses, for 7, 14 or 30 days before they alert.',
    'Only what happened in the last 15 minutes sets an alert off. Older events, as the first read of a Security log brings, only teach.']],
  ['1.1.356', [
    'Alerts has its own place in the sidebar: add an alert for anything that can happen, with Everything that can happen, Rules, Fired and Where alerts go.',
    'New alert asks what happens, only when (such as the group, how often, or which computers) and then: the severity, the alert types it goes through, and whether it sends in quiet hours.',
    'Everything that can happen lists 31 things with a switch on each. Sign-ins, Active Directory changes from the AD audit, devices, and Rabbid Lab itself can be alerted on now; the rest say what they still need.',
    'A user in Active Directory has Actions, Alert me about this user, and an Alerts tab with the alerts about them.',
    'Fired alerts stay New until someone acknowledges them. An alert about a user can run a people workflow on them once someone approves it on the fired alert.']],
  ['1.1.355', [
    'When no domain controller answers, the sign-in page says why in a warning over the form: the server is connected to a VPN, it cannot look the controllers up in DNS, or it cannot reach them. The warning goes by itself once one answers.',
    'A domain controller that stopped answering is checked again after 5 seconds instead of a minute.']],
  ['1.1.354', [
    'The news cards on Overview and What’s new show screenshots again: People workflows, Print queues, Offboarding, AD audit, Undo and the Activity report each have one.']],
  ['1.1.353', [
    'Signed out for inactivity now goes to the sign-in page instead of the password card over the page. The page says why, and signing in again returns to the page you were on.']],
  ['1.1.352', [
    'Active Directory, Tools, Workflows: build workflows for users with fields asked for each time they run, such as First name, Department and Manager, and steps that use them.',
    'Steps can create a user (copying the groups of a template user), add or remove groups, set the manager and properties, move, enable, disable, reset the password, set expiration, create a home folder and email someone.',
    'Run a workflow from its panel, or from a user with Actions, Run workflow. Steps run in order within your roles and stop at the first failure, and each run lists how every step went.',
    'Undo run puts back everything a run changed at once. A run that created a user is undone by deleting that user. Managing workflows takes the new Manage people workflows permission.']],
  ['1.1.351', [
    'A print server printer in Devices, Printers now has Queue and History tabs. The queue updates every 5 seconds, and jobs can be paused, resumed, restarted and cancelled, one at a time or ticked together.',
    'Print jobs, a new tab beside Printers, lists the jobs in every print queue with Printer, Owner and Status filters, and each job opens in the side panel.',
    'Pause printing and Cancel all jobs work on a whole printer. These need the new Manage print queues permission, and they run as the service account, which needs Manage documents on the printer.',
    'History lists finished jobs from each print server PrintService log and keeps them for 5, 15, 30, 60 or 90 days, set in Settings, Devices. If the log is off, the tab says how to turn it on.',
    'The Run stage now button in Offboarding shows its icon again.']],
  ['1.1.350', [
    'Offboard users in three stages from Actions, Offboard: on the last day, then 7, 14 or 30 days later, then 30, 90 or 180 days later. Each step is a switch, and the last day can be now or any date and time.',
    'Stage 1 can disable the account, reset the password, sign them out of their computers, hide them from address lists, move their direct reports to someone else, clear their phone and office, add a note and email their manager.',
    'Later stages can remove groups except the ones kept, move the account to another OU, disable the computers they manage, move the home folder to an archive share, then delete the folder and the account.',
    'Users get an Offboarding column and an Offboarding tab with each stage, what it did, Run now, Retry, Edit and Cancel the rest. Whoever scheduled it gets an email the day before a stage runs, and each change can be undone like one made by hand.']],
  ['1.1.349', [
    'Loading placeholders follow the theme, so light themes show light grey blocks instead of dark ones.',
    'A list that is still loading shows its placeholders under its own column headings.']],
  ['1.1.348', [
    'AD audit shows the old value and new value of each change, who made it and the domain controller it was made on, read from the Security log of each domain controller. It is grouped by operation, such as Priya Nair modified 4 attributes on Greg Sutton, and Group by can turn that off.',
    'Users, groups and computers have a History tab in their side panel: every change to them, old to new, with Undo on the ones made in Rabbid Lab.',
    'A domain controller that does not record changes is named at the top of AD audit with how to fix it. Changes are kept for 90 days, or 30 days or a year under Keep changes for.']],
  ['1.1.347', [
    'Undo for Active Directory changes. Edits, group membership, enable and disable, account options, expiry, moves, renames, attribute edits and deletes into the Recycle Bin can be undone for 30 days.',
    'The toast after a change has Undo. The Activity log has it too: a row opens the side panel with the values before and after and Undo, and Actions, Undo undoes the selected rows.',
    'Undo needs the same permission as the change. It refuses when the object was changed again since, and says what changed. A password reset, an unlock, or creating an object says why it cannot be undone.']],
  ['1.1.346', [
    'The Activity log has a summary on top: how many entries, sign-ins, changes and problems in the chosen period, then By user and By area with share bars. A row opens the side panel with its latest entries.',
    'Report, next to Export, opens a print preview of the Activity report for the chosen period, ready to print or save as PDF.',
    'Settings, Reports can email the Activity report daily, weekly or monthly to your email notifications, with every entry attached as a CSV. It is off until you turn it on, and Send a test report sends one now.']],
  ['1.1.345', [
    'Check for updates comes back 3 seconds after a check instead of a minute.']],
  ['1.1.344', [
    'Toasts go away on time even while you are on another tab. Before, their timer stopped in the background, so coming back found old toasts still up.']],
  ['1.1.343', [
    'Check for updates rests for a minute after each check and says Checked just now, so clicking it again does nothing until then.',
    'A toast with the same words as one already showing renews that one at the top instead of stacking another copy.']],
  ['1.1.342', [
    'The Use at your own risk notice opens as soon as the sign-in page loads, before you type anything. Accepting it is sent with the sign-in and saved for your account. For now it opens on every visit.',
    'Decline hides the sign-in form and says why, with Read the notice to open it again.']],
  ['1.1.341', [
    'The sign-in page no longer shows an Up to date pill at the foot of the card. The pill shows only while an update is available, downloading, installing or failed.']],
  ['1.1.340', [
    'Every account accepts a Use at your own risk notice before its first sign-in. It opens over the sign-in page after the password and code, and the tick wakes up once you have read it to the end. Decline signs nobody in, so the console never opens.',
    'Accepting and declining go to the Activity log with the notice version. The notice is asked again only if its wording changes, and everyone signed in now signs in once more to accept it.',
    'Setup shows the same notice after the license agreement, and Next waits until it is read to the end and accepted.']],
  ['1.1.339', [
    'Signed out for inactivity now locks the page in place: the sign-in background covers it with a short card for your password. Unlock and you are back on the same page with the same panel open. Sign in as someone else goes to the sign-in page.',
    'Connection lost brings up the opening window over the blurred page. It tries the server every 5 seconds and shows each attempt, then reads everything again when it answers. After 2 minutes it goes to the sign-in page as soon as the server is back.']],
  ['1.1.338', [
    'Resizing the window no longer makes the sign-in background jump to a new picture, so the glass card over it no longer seems to change. The background stretches to the new size instead.']],
  ['1.1.337', [
    'The update window is in the same style as the opening screen and stays up until the update is over. It has no Hide button, and nothing in it moves when it turns green at the end.']],
  ['1.1.336', [
    'Windows, the side panel and menus no longer show a white box around them when they open after you used the keyboard.']],
  ['1.1.335', [
    'After you sign in, the sign-in card fades away and the opening window comes up in the middle of the same background, then the background fades into the console.']],
  ['1.1.334', [
    'The opening screen is a smoked glass window over the sign-in background, with a row for each read that turns from Loading links to Loaded links and shows what came back. It never changes size.',
    'Settings, Appearance, Opening screen picks the window (With each read, Small window or Full screen), when it plays and what it says after an update, and Show it plays it. Its style is under Style, Opening screen.']],
  ['1.1.333', [
    'The sign-in card is larger and in smoked glass by default, with a motivational quote on its left side. Settings, Appearance, Sign-in page sets the card (whole card, open left side or styled left side), its style and glass opacity, its size, the quote, the kind of quote and your own quotes.',
    'Settings, Appearance has Style: one style for the whole app (Solid, Smoked glass, Frosted glass or Dark) with its glass opacity. Windows, Side panel, Menus and Toasts can each follow it or have their own, and Use everywhere sets them all to follow it.',
    'System in Settings, Appearance uses the theme, layout, style and toasts saved on the server for the lab, and follows them when they change. People allowed to change the lab look can save theirs for everyone.']],
  ['1.1.332', [
    'Toasts stack instead of replacing each other. Each has a close button and a line along its foot for the time left, which stops while the pointer is on it. Long work turns into its result in the same toast.',
    'Settings, Appearance, Toasts has Type (Pills that stack, Cards or A deck), Position, Style (Smoked glass, Frosted glass, Dark or Solid) with Glass opacity, Show for (up to Until closed) and Errors stay until closed. The default is pills that stack at the top middle in smoked glass.',
    'Links in toasts are plain words instead of the accent colour.',
    'Settings pages show each section as its own panel with a line between settings, so they no longer read as one long run of text. On Full width a page of settings stays narrow enough that each control sits near its name.']],
  ['1.1.331', [
    'Reloading the console no longer flashes the top bar and the empty sidebar. Until the page is ready only the plain background shows, then all of it appears at once.']],
  ['1.1.330', [
    'The update pill on the sign-in page keeps its size while it checks. The refresh button spins in place, and clicking it again during a check does nothing, so the card no longer jumps around.']],
  ['1.1.329', [
    'Every page refreshes itself while it is open. Lists, counts, side panels and the sidebar update within seconds, and your ticks, filters, open panel and typing are kept.',
    'Links shows changes made by other people without a refresh.',
    'Text across the console, the client, Setup and the wiki uses standard admin terms, for example Approve, Pending approval, Access denied, and Passed, Warning and Failed in Domain health.',
    'Sync uses Active Directory terms: In sync, Replicated 2 changes, 3 changes pending and Unreachable.',
    'The floating bar on Links has a split Add a link button. Its arrow adds a group.']],
  ['1.1.328', [
    'Sync updates by itself while it is open, so a change made on any domain controller shows up within seconds without a refresh.',
    'Sync keeps the last day of changes listed, so a change that Active Directory copied by itself before you clicked Sync still shows, marked On every DC.',
    'The Sync lists have one thing per column (name, where, change and result each get their own) and plain wording such as Already up to date and Got 2 missing changes.']],
  ['1.1.327', [
    'The News & Changelog divider on Overview is larger, so it reads as the heading of that row.']],
  ['1.1.326', [
    'The page area has its own thin scroll bar drawn over its right edge, so the page never moves when it comes or goes and banners run to the edge, in Chrome too.',
    'Scroll bars everywhere are thin and have no arrows.',
    'The news row on Overview has a slim News and changelog divider over it, a small label on its picture, and an All versions tile at its end.']],
  ['1.1.325', [
    'Sync says Nothing to sync when a domain controller already had every change, and Synced 3 changes when it got some. There is no gap under the column names any more.',
    'The wide news card on Overview shows a screenshot of the feature instead of the coloured squares.']],
  ['1.1.324', [
    'Sync: the flask fills while a domain controller waits and syncs, and fills to the top before the tick shows, even when a sync is over in a moment.']],
  ['1.1.323', [
    'Sync lists every change since the last sync in one list with the copies, each with where it was made and how many domain controllers have it. Click one to see where it is and what changed. The lists have column names.',
    'The sign-in page is about a fifth smaller.',
    'The icon on Settings, Updates is the icon alone, in the colour of where things stand, without the square behind it.',
    'More pages show placeholders while they load instead of zeros or Nothing yet, and a read that fails no longer leaves a placeholder pulsing.']],
  ['1.1.322', [
    'The window no longer scrolls as a whole: the top bar and the side menu stay put and only the page scrolls, so nothing changes width when a scroll bar comes or goes, and a short page has no empty strip down its right edge.']],
  ['1.1.321', [
    'News and changelog on Overview shows the newest feature as a wide card with a picture, then the three newest versions, each with its date, kind and a short title.',
    'The list of every version is now a timeline: the date down the left, and a card for each version with its kind, title and notes.',
    'Sync: every row shows Waiting the moment a sync starts, the flask and line never run backwards, the words line up with the list under them, and finished rows keep plain words with a green tick. Sync all without Entra Connect syncs the domain controllers only.',
    'The red dot on Domain health shows from the start, without opening it first.']],
  ['1.1.320', [
    'Sync is a new page under Directory. Sync DCs copies every change between all your domain controllers, Sync Microsoft 365 runs Entra Connect (Delta or Full) through the client on its server, and Sync all does both.',
    'The Sync page lists each change since the last sync, which domain controllers have it, and every copy made, newest first. Click a row to see what went wrong and retry.']],
  ['1.1.319', [
    'Hints on buttons show the moment the pointer is on them, with no wait.']],
  ['1.1.318', [
    'Refreshing the console no longer brings up the opening flask screen. It shows only after you sign in or after an update.',
    'In Full width, pages no longer get narrower or wider going between one that scrolls and one that does not.']],
  ['1.1.317', [
    'The signed-out note on the sign-in page is now a grey box with light words and an amber clock, instead of amber words on a brown box.']],
  ['1.1.316', [
    'The sign-in page no longer jumps sideways when a scroll bar appears, for example when the signed-out note shows on a short window.']],
  ['1.1.315', [
    'The Background pill at the foot of the sign-in page is now a two-part button: the background name, then an arrow.']],
  ['1.1.314', [
    'Wrong passwords now slow a name down and then lock it. Each wrong password makes the next try for that name wait longer, from 2 seconds up to 5 minutes, and the 10th locks it. Settings, Sign-in can make that the 3rd or 5th.',
    'A locked name is unlocked in Settings, Sign-in, after typing UNLOCK, by anyone whose role has the new Unlock sign-ins permission. A locked administrator gets back in by typing the password and the authenticator code together.',
    'Signing in on the server itself is never locked, and --unlock name on the server unlocks a name.',
    'A browser that has signed in as you before keeps its own count, so wrong passwords from somewhere else do not lock you out of it. A changed password makes it a stranger again.',
    'Wrong MFA codes count toward the same lock. Locks and counts are kept through restarts and updates.',
    'Domain accounts lock here one wrong password before the domain policy would lock them itself, so wrong passwords typed on this page stop short of locking the account in Windows.',
    'A script hammering the sign-in is turned away after 120 requests a minute from its address, before anything is checked, and for 15 minutes if it keeps going.',
    'The Sign-ins keep failing alert also tells you when an account locks.',
    'The limit of 10 wrong passwords per address counts an IPv6 computer by its network, so it cannot change address for fresh tries.',
    'On the sign-in page, switching between the domain and a local account no longer moves the form: which one it is shows under the button. Use a local account instead sits closer to that line and has an icon.']],
  ['1.1.313', [
    'The sign-in page no longer says it is installing an update when the server just cannot be reached, and it no longer asks every second while it waits.',
    'The arrow on the Domain and Domain controller boxes opens the list every time. A quick click could open it and shut it again.',
    'Changing the domain twice in a row no longer shows the controllers of the first one.',
    'After a wrong password the box goes back to hiding what is typed, even if Show password was on.',
    'Signing out only works from the console itself, so another website cannot sign you out.',
    'A wrong password goes through the same steps whether or not the username is an account, so how long the answer takes does not give away usernames.',
    'Sign-in code cleaned up: unused parts removed and repeated code folded together. Nothing looks different.']],
  ['1.1.312', [
    'A Background pill at the foot of the sign-in page picks the background and the theme for that browser. The background set in Appearance stays the default.',
    'The sign-in backgrounds are lighter on the computer. They draw 30 frames a second at the most instead of one per screen refresh, and Glass and Lava lamp draw at a quarter of the pixels.',
    'Starfield has far fewer stars, and shooting stars come less often.',
    'The time on the sign-in page is a little lighter again, and the tagline sits closer to the lab name.',
    'Check for updates no longer says you have the newest version when GitHub still hands out the old release list just after a release.']],
  ['1.1.311', [
    'The top bar no longer shows whether all sensors are up.',
    'With an update to install, Updates in the top bar turns into a pill in your accent that says which version, and opens the Updates page. It shows downloading and installing the same way, and turns red if the update did not install.']],
  ['1.1.310', [
    'No empty strip down the right edge of the console on a page too short to scroll. Room for the scroll bar is kept only with the Centered page width.']],
  ['1.1.309', [
    'The time on the sign-in page is a little lighter.']],
  ['1.1.308', [
    'The sign-in boxes are smaller, with each name inside the box that moves up as you type. The avatar stays a person, and Sign in is less round.',
    'The foot of the sign-in card is centred: whether it is up to date in a small pill with the refresh icon, and the computer and version under it.',
    'The time on the sign-in page is bold, in the same type as the name of your lab.']],
  ['1.1.307', [
    'A new sign-in form: a ringed avatar over Welcome back that takes the initials of the username as you type it, boxes as lines with small labels, a round Sign in button, and where it signs in (the domain and controller) under the button.',
    'The foot of the sign-in card is one line: whether it is up to date, the computer and version, and a refresh icon to check now.']],
  ['1.1.306', [
    'The sign-in backgrounds look the same on every screen: a 1440p monitor shows the same fine sparks, stars and bubbles as a 4K one, instead of fewer, bigger ones.']],
  ['1.1.305', [
    'The sign-in page always has the Day bar on its left, and the Left side setting is gone from Settings, Appearance.',
    'The Sign in heading is bigger.']],
  ['1.1.304', [
    'Themes in Settings, Appearance: System, Dark, Light, Carbon, Mocha and Slate. Each person picks their own, kept in their browser, and the sign-in page wears it too. System follows Windows light or dark.']],
  ['1.1.303', [
    'Fizz is back as a sign-in background, as a few thin streams spread across the page with far fewer bubbles. Ink is gone; a lab that picked it shows Squares.']],
  ['1.1.302', [
    'The left side of the sign-in page is darker.',
    'Sign-in backgrounds are now None, Squares, Bubbles, Glass, Network, Fireflies, Lava lamp, and new Starfield, Embers and Ink. A lab that picked one of those taken out shows Squares.']],
  ['1.1.301', [
    'The left side of the sign-in page lines up: the time, date and name start at one edge, with the same space above the time as under the name.']],
  ['1.1.300', [
    'Your name is back beside your avatar, with a switch to hide it in Settings, Account, Name in the top bar. It is just for you, in that browser.']],
  ['1.1.299', [
    'The top bar shows just your avatar, without your name. Your name is still in the menu it opens.']],
  ['1.1.298', [
    'The sign-in page is wider, with the time and the name of your lab on the left and the form on the right.',
    'Settings, Appearance has a Sign-in page section: pick the left side (Day bar or Clock) and what moves behind the card (None, Squares, Bubbles and ten more), with a preview.']],
  ['1.1.297', [
    'Rabbid Lab Dev only: signing in on the server itself, the code step has a Skip MFA this time checkbox, so testing there does not need your phone. It is on in Settings, Developer, and other computers still need the code.']],
  ['1.1.296', [
    'MFA is required for everyone, like Datto RMM. After this update everyone is signed out once, and each person sets up an authenticator app at their next sign-in, including whoever sets Rabbid Lab up. Roles no longer have a Require MFA switch.',
    'Reset MFA gives a one-time code to hand over. With it and their password, the person sets up their new phone at the next sign-in. --reset-mfa on the server prints the same kind of code.',
    'Settings, Account has Move to a new phone instead of Turn off, and warns while only one administrator has MFA.']],
  ['1.1.295', [
    'Links and Sensors keep their bar under the banner, and once you scroll past it a dock at the top holds the views, Refresh icons and Add.']],
  ['1.1.294', [
    'New on Active Directory, Devices and Group Policy says what it makes, such as New user or Add computers, in a thin grey outline. The bar under the banner is slimmer, with New in line with the list.',
    'Disconnect service account names the account in the line under it, and you type its name to confirm.']],
  ['1.1.293', [
    'A tagline under the lab name, in Settings, Appearance. It shows in the top bar, the Overview banner and the sign-in page, and can hold tags like {username} and {hostname} that fill in for whoever is looking.']],
  ['1.1.292', [
    'This machine on the Overview says Windows 11 instead of Windows 10.0, 1 hour instead of 1 hours, and shows the data folder in the same font as the rest.',
    'This machine drops the sensor email line, which always said not set up.']],
  ['1.1.291', [
    'Add a sensor opens again. It broke in 1.1.284 when the Notes tab was added.',
    'Restore in the Recycle Bin is a normal button again, not a huge icon.']],
  ['1.1.290', [
    'Edit and Clear always show on an attribute menu. When they can not be used they are greyed out and say why: outside the service account scope, your roles, or what the service account may write.',
    'The Attributes tab and the Attribute browser say Read only here, and why, when nothing on that object can be changed.',
    'The update window has no shadow around it.']],
  ['1.1.289', [
    'The Find box and Show empty on the Attributes tab line up.']],
  ['1.1.288', [
    'Users, groups and computers have an Attributes tab in the side panel: every attribute they have in Active Directory, as ADSI Edit shows them, with Find, Show empty and Export.',
    'Each attribute row has the Attribute browser menu: copy it, or edit and clear it with Edit attributes in your role. The tab says how many are set before you click it.']],
  ['1.1.287', [
    'Member of, and Members on a group, have ticks and Select all in the side panel, with Remove (and how many) beside Add, so several come out at once. The cross on a row still takes out one.',
    'The line under the open side panel tab sits right under its name.']],
  ['1.1.286', [
    'Every side panel tab shows when the window is narrow: the tabs close up, then wrap onto a second line, instead of folding under More.']],
  ['1.1.285', [
    'Notes load in the console again: reading them was refused as if it were a change.',
    'Side panel tabs that do not fit when the window is narrow go under More at the end, instead of running off the edge. The open tab always stays out.']],
  ['1.1.284', [
    'Notes: computers, AD users, groups and computers, and GPOs have a Notes tab in their side panel, with bold, lists, code, links and more. The tab shows how many before you click it.',
    'Everyone who can see something can read and add its notes. You change and delete your own, and whoever can change that kind of thing can delete any of them. All of it is in the activity log.']],
  ['1.1.283', [
    'Six domain checks in the script library to run on any computer: Domain trust (secure channel), Domain controller it uses, Every domain controller, Domain trusts, Account scripts run as, and a Domain report with all of them. They only read.']],
  ['1.1.282', [
    'Check for updates keeps its size while it says Checking, and when Install now shows up beside it.']],
  ['1.1.281', [
    'The rows switch by View really lines up with the Refresh and Export box now: an old margin from the tabs row was lifting it.']],
  ['1.1.280', [
    'Boxes stay dark while the browser shows its saved names and addresses to fill in, instead of turning blue.',
    'The rows switch lines up with the Refresh and Export box beside it.']],
  ['1.1.279', [
    'View with Compact or Relaxed rows, Refresh and Export sit at the right end of the list tabs (People and System accounts, Computers and Local admins) instead of the bar under the banner.',
    'Active Directory, Devices and Group Policy have one plain New in the bar under the banner, like the bar on Links. New makes what the open list holds, and its arrow has everything the page makes.']],
  ['1.1.278', [
    'On Active Directory, Devices and Group Policy, Compact or Relaxed rows, Refresh and Export moved up to the right end of the bar under the banner, after View, like Links. The list keeps Actions, Group by and the count.']],
  ['1.1.277', [
    'Users, Groups and Computers in Active Directory have far more columns to show and filter by: address, phone numbers, employee ID, home folder, profile path, logon script, logon and bad password counts, custom attributes 1 to 15, SID, distinguished name, changed, member of, and each account option as yes or no.',
    'Computers add the pre-Windows 2000 name, service pack, password last set, managed by, service principal names, Kerberos encryption types, when the LAPS password changes next, and trusted for delegation. Groups add managed by, created, changed and SID.']],
  ['1.1.276', [
    'Add/remove filters lists every column the list has, not only the few it picks to show at first.']],
  ['1.1.275', [
    'Saving a filter asks what to call it, and each saved filter under Load filter has a pencil to rename it. What it filters shows when you hover it.']],
  ['1.1.274', [
    'The search in the filter bar asks what fits the column picked: more than, less than or at least for a number like Errors, in the last or more than so many days for a date, and is yes or is no for a column that is one or the other.',
    'A computer panel shows how many accounts, printers and Group Policy objects it has as soon as it opens, before you click those tabs.',
    'Clicking a row no longer sometimes selects all the text in the side panel.']],
  ['1.1.273', [
    'Active Directory has one split New button in the bar under the banner: New makes what the open list holds, and its arrow has New user, New group and New computer.']],
  ['1.1.272', [
    'The cogwheel on Links and Sensors moved from the banner to the right end of the bar under it, after View. Its menu is the same.']],
  ['1.1.271', [
    'Check for updates turns its icon while it asks, and says you have the newest version in a toast instead of a green line beside the button.']],
  ['1.1.270', [
    'Clicking the open row again folds the side panel into the strip on the right, the same as the round button, instead of closing it.']],
  ['1.1.269', [
    'The install line in Add computers wraps again, so the window no longer scrolls sideways and its Copy button is back.']],
  ['1.1.268', [
    'Active Directory, Devices and Group Policy have the command bar under the banner, like Links. New user, New group, Add computers, New GPO and the rest are there now, instead of the split New button on the list.']],
  ['1.1.267', [
    'Load filter and Clear in the filter bar are plain text now, not in the accent colour.']],
  ['1.1.266', [
    'The round › on the side panel folds it into a thin strip on the right instead of closing it. Click the strip or the row to open it again; the × still closes it.']],
  ['1.1.265', [
    'The ⋮ on a column name can pin that column to the left or right, so it stays put when the list scrolls sideways. It can also autosize every column and open Choose columns.']],
  ['1.1.264', [
    'Boxes the browser fills in, like a saved username or password, stay dark instead of turning white, on the sign-in page and everywhere else.']],
  ['1.1.263', [
    'Links and Sensors have a command bar along the bottom of the banner: Add a link or Add a sensor, New group, Refresh icons on Links, and the view on the right.']],
  ['1.1.262', [
    'The new-tab sign-in check from 1.1.261 is gone: a reload showed the page and then went to sign-in. Closing the last tab ends the session as it did before.']],
  ['1.1.261', [
    'Refresh on a list shows it is working: the icon turns and the flask covers the list while it reads again.',
    'Closing the console tab signs you out. A new tab asks you to sign in again, unless another console tab is still open, and a reload keeps you signed in.']],
  ['1.1.260', [
    'Links and Sensors have the same bar as the other lists: the views, Refresh icons, and Add a link or Add a sensor with New group under its arrow. Add a link and Add a sensor moved there from the banner.',
    'The arrow on a New button is the same colour as the button, whatever the accent.']],
  ['1.1.259', [
    'The bar over every list is redone. Actions and Group by look like the filter chips, Refresh and Export are icons side by side, and New has an arrow with the other things the page can make.',
    'Side panels have an orange Edit button next to Actions. When your role is not allowed to edit, or the thing is built in, it stays there in grey and its hint says why.']],
  ['1.1.258', [
    'The side panel has a round arrow button on its left edge that closes it.']],
  ['1.1.257', [
    'The side panel has square corners.']],
  ['1.1.256', [
    'The side panel can be dragged wider or narrower by its left edge, and it keeps that width. A double-click on the edge puts it back.',
    'In the side panel the name, the facts under it and the tabs stay put while the rest scrolls, and the sections have bigger text and more room.',
    'Actions menus under Devices are one plain list now, with sub-menus that open to the side. The bar above the list says how many are selected, such as 2/7 Items selected.',
    'The line under a page title stays on one line, so the banner no longer grows taller in a narrow window. Some of those lines are shorter too.']],
  ['1.1.255', [
    'Every scroll bar is the same thin, dark one now, open drop-down lists included. They used to show the grey Windows scroll bar with arrows.',
    'Roles that can run or write scripts get Install apps, so Installs shows under Devices for them too.']],
  ['1.1.254', [
    'Closing the last console tab signs you out a few seconds later, so opening it again asks you to sign in. A refresh, or another console tab still open, keeps you signed in.',
    'The Browse heading on Group Policy lines up with the one on Active Directory and Devices.']],
  ['1.1.253', [
    'Updates download much faster: the installer now comes from GitHub in pieces over six connections at once, so one slow connection no longer holds up the whole download. It takes effect from the update after this one.',
    'The More button on the Overview banner is gone. The activity log, the release notes and the wiki are in the top bar and the menu.']],
  ['1.1.252', [
    'Links and Sensors filter by group in the filter bar now, with a Group chip that shows how many are in each and can pick several at once. The All groups button is gone.']],
  ['1.1.251', [
    'Signing in over plain HTTP from another computer is refused, so a password or session never crosses the network unencrypted. The sign-in page says why and what to do. Signing in on the server itself still works.',
    'A reverse proxy that does HTTPS in front of Rabbid Lab now counts as HTTPS. Only proxies on this machine, or listed in Proxy:Trusted, are believed.',
    'AllowPlainHttp set to true lets plain HTTP sign-ins through, with a warning on the sign-in page. Only use it on a network you trust completely.']],
  ['1.1.250', [
    'A failed sign-in is logged under the username only when it is an account here, or for Active Directory one that has signed in here before. Anything else shows as Unknown user, so a password typed into the username box never lands in the log.',
    'An MFA secret being set up is kept encrypted until its first code, like saved ones.',
    'A Windows account password is never sent to a computer whose client connects over plain HTTP. The page says why: connect the client with the https address of the server.']],
  ['1.1.249', [
    'Active Directory and Windows accounts are checked again every 5 minutes while signed in. One that is disabled, deleted, has its password reset or is in no role any more is signed out, and a change to its groups changes what it can do.',
    'The Confirm window (your password or MFA code) now comes up before AD password resets, new AD users and AD group changes, Windows accounts and Administrators changes, local accounts and their passwords, putting people in roles, giving a role more permissions, turning off required MFA and resetting MFA.',
    'With an HTTPS console the sign-in cookie is only ever sent over HTTPS. On port 443 by name, the browser is also told to always use HTTPS (HSTS).',
    'The server no longer accepts Keep me signed in from a request, and any session kept that way ends. Sessions end a few minutes after the last page closes.']],
  ['1.1.248', [
    'Devices has an Installs page: Chrome, Firefox, VS Code, Git, 7-Zip and 23 more apps that winget installs for everyone on a computer. Tick apps or open one, then Install. It goes out as a job, and workflows can install apps too.',
    'Visual Studio Code also adds the Claude Code extension in VS Code for each person who uses the computer: straight away for whoever is signed in, and for everyone else when they sign in.',
    'Add an app puts any winget package on the page by its ID. Installing apps is its own permission under Devices.',
    'Links and Sensors have the same filter bar as the other lists, in place of Find.',
    'The admin login for Group Policy changes is no longer kept by the page for 15 minutes. It is sent with that change only, and password boxes are emptied as soon as they are sent.']],
  ['1.1.247', [
    'Every side panel now has its buttons at the end of the name, like users and computers got in 1.1.246: the main one first, then the rest. Two sit side by side, and more than that go under Actions.',
    'A Group Policy Object shows its status, how many places it is linked to, its WMI filter and when it last changed in a row under its name.']],
  ['1.1.246', [
    'The side panel is wider and laid out again. What can be done sits at the end of the name, the main thing as one button and then Actions, with the first facts in a row under it.',
    'Its sections are cards that fold on a click of their heading, facts read as label and value in two columns, and a tab that lists things says how many.',
    'The new header is on users, groups and computers in Active Directory and on computers in Devices so far. Every other panel has the cards and the columns.']],
  ['1.1.245', [
    'Lists have a new filter bar: a search of one column or all of them, then a chip for each column worth filtering by. A chip lists the values in that column with how many rows have each, and Add/remove filters picks which chips show.',
    'The arrow at the end of the filter bar opens every chip out side by side, to tick values without opening each one.',
    'The save button keeps a filter under Load filter. The conditions window is still there, as Advanced filter in the same menu.',
    'Group by gathers a list under a heading for each value of a column, with a count. The dots beside every column name sort by it, group by it or hide it, and Columns moved to the end of the column names.',
    'A list now sits in a card under its own bar: Actions, Group by, how many rows, Compact or Relaxed, Refresh, Export. States show as a round mark and the word. This is on Active Directory, Devices and Group Policy so far, and every other table has the new grid.']],
  ['1.1.244', [
    'New script for when the server was removed before its clients: Tools/Remove-RabbidLabClient.ps1 clears the lock and uninstalls the client. Run it on the computer as administrator, for many with -ComputerName, or as a Group Policy startup script to get the ones that are off.',
    'The Remove page of Setup and the wiki say where that script is.']],
  ['1.1.243', [
    'Removing the server with all of its data now uninstalls the client on that same computer too. It used to be left behind, locked to a server that was gone, and could not be uninstalled.',
    'The Remove page of Setup says how many other computers still have the client. Uninstall it from them first, because they stay locked once the server is gone.']],
  ['1.1.242', [
    'Local admins is a tab beside Computers on Devices, not an entry of its own in the list. Members and People are its views, down the left where the views of Computers are.',
    'Pages use the full width of the window by default. Centered is still there in Settings under Layout.',
    'Installing Group Policy Management shows a percentage while it runs. When Windows installs it and asks for a restart, the page says that and no longer calls it a failure.',
    'The Watch it switch in Add a link is now called Alert when it is down.',
    'After a client update the old tray icon takes itself down. The new service used to end it first, which left a dead icon in the tray until the mouse passed over it.',
    'Missing updates count a driver when Windows marks it as one it installs itself, which is how its Update page sorts them. The mark used before left out a driver that page listed. Check for updates also says what was installed in the last two days and by what.',
  ]],
  ['1.1.241', [
    'Check for updates and the missing count also ask Microsoft Update directly and, on Windows Server, its own scan, because asking every registered update service still missed updates the Windows Update page shows. The check ends with a line saying what each source answered.',
    'A new built-in script, Windows Update: what every source says, lists a computer its update settings and what each source offers, for when the count and the Windows Update page disagree.',
    'Install Windows updates also installs what only the Windows Server scan lists.',
  ]],
  ['1.1.240', [
    'The console can answer on port 443 as well as its own port, so https://name opens it with no port typed. Turn it on under Settings, Console address, Port and firewall. Its own port keeps working, computers in Devices keep using it, and typing just the name now lands on the address with no port.',
    'Turning port 443 on or off restarts Rabbid Lab, which takes a few seconds, and the page comes back by itself. If another program on the server has port 443, the page says so and nothing else changes.',
    'Updating the client no longer leaves a dead Rabbid Lab icon in the tray. The icon closes itself when the update asks it to, where it used to wait to be stopped.',
  ]],
  ['1.1.239', [
    'Missing Windows updates now match the Windows Update page. Windows keeps several update services and its page adds them together, while Rabbid Lab asked only one, so a server showed 1 missing where Windows showed 5. Every service is asked now and each update counts once. A computer pointed at a WSUS server is still asked through that alone.',
    'Check for updates lists what is missing, then what is offered but not counted and why: antivirus definitions, optional drivers, or a new version of Windows.',
    'Install Windows updates installs from every service too, with antivirus definitions, and leaves optional drivers and new versions of Windows alone.',
  ]],
  ['1.1.238', [
    'The client window on a computer no longer flashes every few seconds while it is open. It was making its list of facts again from nothing each time, where now it only changes what changed.',
  ]],
  ['1.1.237', [
    'The Org chart is a real chart now, the one from NorthStack AD: each person a building, managers taller with their initials on a sign, every team on a platform under its manager, joined by reporting lines. Drag to move it, scroll to zoom, Fit shows it all.',
    'Click someone to light up their line to the top and open them in the side panel, with who they report to and who reports to them. Show only this line draws just their line. Expand all, Collapse and the pill under each manager open and close teams.',
    'Find a person, at the top left, searches by name, username, title or department and goes to whoever you pick. It used to only tint boxes.',
    'By department is its own view, and the chart downloads as a picture or a drawing.',
  ]],
  ['1.1.236', [
    'Missing Windows updates are counted the way the Windows Update page lists them: everything that is not installed, with the drivers Windows picks itself, where only software counted before. Antivirus definitions are listed but not counted, since they come several times a day.',
    'A computers Updates tab says when Windows Update was last asked. A computer whose Windows Update does not answer is asked again in half an hour, not six, and one that never answers is reported under Errors.',
    'Group Policy errors on a computer leave out two things that are not errors: Windows not being able to measure the link speed, and a part of Group Policy only saying it completed. A part that really failed says which one and its error code.',
  ]],
  ['1.1.235', [
    'Printers asks each printer about itself over SNMP and shows its toner. A Toner column gives the supply with the least left, and a printer panel has a bar for every supply with the model, serial number and pages printed. A supply at 10 percent or less is listed under Problems.',
    'Model, Serial number and Pages printed are columns too. Printers are asked with the read community public, a few at a time, and the answers are kept for six hours. Refresh asks again.',
    'A printer a computer has by WSD shows its address, when its location gives it.',
    'A link to a site that sends you to a sign-in page somewhere else no longer takes that page as its name and icon, such as Something went wrong with a Microsoft logo. Refresh icons puts the right icon on a link that has the wrong one. Its name is yours to change.',
  ]],
  ['1.1.234', [
    'Printers shows grey placeholder rows under its headings while it is being read, where it used to say Reading the list. Local admins, Scripts, Jobs and Workflows do the same.',
  ]],
  ['1.1.233', [
    'Devices, Printers finds your print servers by itself and lists every printer they share, not only the ones listed in Active Directory. It asks each Windows Server in the domain over file and printer sharing, as this server, and only reads.',
    'Each printer shows its print server, address, status and jobs waiting, and a Problems column says what looks wrong: a queue that is offline, one printer shared twice, a stale listing in Active Directory, or computers printing around the server.',
    'A Print servers tab lists the servers that share printers and the ones that could not be asked, with why. Refresh asks them again.',
    'A printer on a server and the same printer on computers is one row now, with those computers on it.',
  ]],
  ['1.1.232', [
    'Devices, Deploy the client is two short cards now instead of a page of text: what deploying does as six small tiles, the server address and the button together, and the Intune path in a box with a copy button.',
  ]],
  ['1.1.231', [
    'Devices, Printers also lists the printers your print servers publish in Active Directory, with their print server and location. Open one to see its share and which computers have it.',
    'How the sensors are doing moved from the Overview banner to the top bar, beside the version, so it shows on every page. It is green when all are up and red with a count when some are down.',
    'Toasts show at the top middle unless you picked somewhere else in Settings, Appearance.',
    'Deploy the client says plainly when nothing has gone out with Group Policy yet.',
  ]],
  ['1.1.230', [
    'The banner squares and its second glow follow the accent colour, on every page and on the sign-in page. With the standard accent they look as they always did.',
  ]],
  ['1.1.229', [
    'Active Directory shows its grey placeholder rows and numbers every time it reads a list, from the moment the page opens, not only on later visits.',
    'Initials leave out brackets and other marks: (service) ADFS shows SA, not (A.',
  ]],
  ['1.1.228', [
    'Fixed the Overview banner when an update is waiting: Check for updates showed a huge icon instead of a normal button beside Install now.',
  ]],
  ['1.1.227', [
    'The cogwheel on Links and Sensors is the same height as the buttons beside it again.',
    'Links reads more plainly: No links yet, add the stuff you log into every day, and the check tile says Every minute.',
  ]],
  ['1.1.226', [
    'Banner numbers are tiles now: an icon, a thin line, then the number over a spaced label, with the buttons straight after.',
    'The Overview banner has Check for updates with its icon, a More menu (Activity log, What is new, Wiki), and how the sensors are doing when there are any.',
    'The top bar shows the icon, a line, then the lab name over a Lab console tagline.',
  ]],
  ['1.1.225', [
    'Clients from the deploy GPO install with QUIET=1: people at the computer see nothing, no install, no tray icon and no messages, and the computer still waits for approval in Rabbid Lab. The Rabbid Lab template has a Hide the client policy to turn it on or off for any computer.',
  ]],
  ['1.1.224', [
    'Group Policy Management can be installed from the console: Install it on the Group Policy page or on Devices, Deploy the client shows the exact command, then runs it as SYSTEM on the server Rabbid Lab runs on. Windows Server gets Install-WindowsFeature GPMC, Windows 10 and 11 the RSAT capability. It takes changing Group Policy and confirming it is you, and the result goes in the activity log.',
    'The top bar and the sign-in card show the icon, a thin line, then the lab name.',
  ]],
  ['1.1.223', [
    'Devices, Deploy the client: one button makes the GPO Rabbid Lab Client, puts the installer in it, and links it to the domain. Every computer installs the client quietly as SYSTEM at its next policy refresh, with no restart, and waits for approval. Stop deploying takes it off the domain.',
    'The client is let past Defender attack surface reduction rules until it is code-signed: the deploy GPO and the client installer both add the exclusion for its one file, and the Deploy page shows the same entry for Intune.',
    'Reloading a page shows the lab name and icon straight away, not Rabbid Lab first, in the top bar, the Overview banner, the browser tab and the sign-in page.',
  ]],
  ['1.1.222', [
    'Every password box in the console has an eye to show what is typed, and it hides again when its window closes.',
  ]],
  ['1.1.221', [
    'What is new and GitHub are gone from the left rail. Both are in the top bar.',
  ]],
  ['1.1.220', [
    'New role permission under Active Directory: See it while read-only. Give it to a role to let its people see Active Directory and Group Policy while read-only is on, in the role scope. People who can set up the service account always can, and only they can turn read-only on.',
    'Roles and people says it plainly: a group panel says everyone in the group gets its roles when they sign in, groups inside it too, and each person role shows which group it came from.',
  ]],
  ['1.1.219', [
    'Read-only Active Directory is now a setting for the whole server, not each browser. Only people who can set up the service account can turn it on, they confirm it is them first, and it goes in the Activity log. Settings, Active Directory has Turn off read-only.',
    'While it is read-only, only people who can set up the service account see the Active Directory and Group Policy pages. Everyone else waits for the service account, and the server refuses their reads.',
  ]],
  ['1.1.218', [
    'Under the service account card, the list down the left shows grey placeholder lines like the rest of the page, and the Group Policy toolbar and numbers are hidden too.',
  ]],
  ['1.1.217', [
    'Every address in Settings, Console address can be removed. Setup host name goes like an added one, with the DNS alias Setup made if you say so. This computer name and IP addresses only come off the list, since the console still answers there, and Show them brings them back.',
    'The port 80 note lists its names with commas.',
  ]],
  ['1.1.216', [
    'The service account card on the Active Directory pages is down to one line, with Not now beside Set up.',
    'Not now opens the Active Directory and Group Policy pages read-only. They read the domain as this server, and changes wait until the service account is set up. Group Policy changes still work with a domain admin login.',
  ]],
  ['1.1.215', [
    'This server has the Actions button at the top of its panel like the other computers, and Install the client here is in its menu.',
  ]],
  ['1.1.214', [
    'The port 80 redirect works when IIS or another Windows web service already has port 80. Rabbid Lab takes only its own host name there, so http://helpdesk goes to the console and everything else on port 80 stays where it was. Setup no longer greys the option out in that case.',
    'Settings, Console address shows which names port 80 sends to the console.',
  ]],
  ['1.1.213', [
    'Banner numbers follow the description straight away, with no blank line between them when the description is one line. Every banner is still the same height.',
  ]],
  ['1.1.212', [
    'Banner buttons sit at the end of the numbers, after a thin line, so every banner is the same height with or without buttons and the empty gap is gone.',
    'The sign-in card is bigger: wider, with larger boxes, button and text.',
  ]],
  ['1.1.211', [
    'Group Policy, under Directory: every GPO in the domain, where each is linked, WMI filters and backups. Make, copy, rename, link, enforce, reorder, back up, restore and delete GPOs, turn their settings off, and pick who they apply to.',
    'A GPO panel shows its settings and who it applies to from its settings report, and saves the full report. Settings, new GPOs, copies, deletes and backups need Group Policy Management on the server.',
    'When the AD service account is not allowed to change Group Policy, the console asks for a domain admin login. It stays in the browser tab for 15 minutes and is never saved.',
    'Each computer has a Group Policy tab, and Devices has a Group Policy list: last refresh, what applied, what did not and why, errors, and the local policy it ended up with. Clients send it every two hours.',
    'Run gpupdate is in the Actions menu of a computer and of a GPO.',
    'Roles have Group Policy permissions. Roles that could set up the AD account get all of them, and roles that see all of AD get See Group Policy.',
    'A computer panel leaves out tab counts of zero, so its tabs fit on one line.',
  ]],
  ['1.1.210', [
    'The cross and bin on rows in a computer panel show all the time now, not only when the mouse is over them: take someone out of Administrators or a group, delete a local account, remove a printer.',
    'Local admins has ticks like the other lists. Actions takes the ticked ones out of Administrators on every computer they were added to, or deletes local accounts. A member panel has a cross on each computer to take them out of just that one.',
  ]],
  ['1.1.209', [
    'Lists on Active Directory and Devices have one bar across the top: Search, Columns and Filters first, then Actions, Refresh, Export and New. Search moved there from the top of the list on the left, and says what it searches.',
    'Every banner is the same height, with room for two lines under the title, so a longer description no longer pushes the page down.',
    'The wiki contents are easier to follow: a line over each part, whole titles, and the open article in bold on a lighter background.']],
  ['1.1.208', [
    'Update the client in the Actions menu: the client installs the version this server has now, instead of at its next try or the next day after an install that did not take.']],
  ['1.1.207', [
    'After an update the opening screen no longer sits for seconds with all its dots lit. It waits at most two and a half seconds for the rest of the page, and the update watch it keeps open does not count. Its last line stays up meanwhile.']],
  ['1.1.206', [
    'The opening screen can no longer stay up for good. If something goes wrong starting the page, the page still shows, and after 15 seconds at most whatever happens.',
    'Software and Windows updates are gone from the Devices list: they are in each computer panel, and a WMI query lists software across computers. Check for updates is in the Actions menu.']],
  ['1.1.205', [
    'Active Directory lists keep one thing in a cell: Users and Computers have a Role column apart from Status (Service account or Privileged; Domain controller, Server or Workstation), and Groups have a Privileged column apart from Group type.',
    'Attribute browser values sit on one line in their row, and Values shows how many there are.']],
  ['1.1.204', [
    'A computer panel shows Wake from sleep and Wake from off apart, and what stops waking from off: Fast startup, or the network card setting. Needs client 1.1.204.',
    'The built-in script Turn on Wake-on-LAN also turns on the network card setting for waking from shut down, whatever its maker calls it.',
    'A computer that does not come online within three minutes of Wake gets a message saying so, with what to check.']],
  ['1.1.203', [
    'Clients from 1.1.203 send back the errors they run into: a client update that did not install, Windows Update not answering, parts of the inventory they could not read, and losing the server. They show in an Errors column, a Has errors view and at the top of the computer panel, with Clear.',
    'The Software tab in a computer panel is a table with Name, Version and Publisher that sorts, with Find.',
    'The Updates tab is one table of updates by name from Windows Update history, missing ones first, each Installed, Failed or Missing. Names need client 1.1.203.',
    'Offline computers are greyed out in Computers and Windows updates.']],
  ['1.1.202', [
    'The Actions menu on Devices is organized in named groups: Power, Sessions, Run, Install and Selection, in two columns, with Remove from Devices at the bottom.']],
  ['1.1.201', [
    'Icons in the side panel lists sit in the middle of their boxes again. A rule meant for small buttons was pushing them left.']],
  ['1.1.200', [
    'The opening screen is about a third smaller: the flask, the name and the line under it.']],
  ['1.1.199', [
    'Updates on Devices no longer turns to Not checked after a client updates itself. The last answer from Windows Update stays until the new one comes in.']],
  ['1.1.198', [
    'Lock, Sign everyone out, Shut down and Send a message on Devices. Lock sends everyone back to the sign-in screen with their apps still open. These are for now: a computer offline for more than 15 minutes does not get them later.',
    'A computer panel has one Actions button with the same menu as the toolbar, in place of a row of buttons.',
    'Accounts on Devices show the same grey person and group icons as the rest of the console.',
    'Wake on a computer that shows Online says it is already on: Wake-on-LAN starts a computer that is asleep or shut down, not the screen of one that is running.']],
  ['1.1.197', [
    'Moving columns works better on every grid: drag a heading sideways and a line down the table shows where it lands, even letting go between headings, and the table scrolls when you drag to its side.',
    'A click on a heading that wobbles a little still sorts, and Esc puts a column back while you move or resize it.']],
  ['1.1.196', [
    'A computer panel has the same actions as the Actions menu now: Run a script, Install Windows updates, Restart, Wake, Query with WMI and Add a printer.']],
  ['1.1.195', [
    'Wake on Devices turns on computers that are off or asleep, with Wake-on-LAN. It is in the Actions menu and in an offline computer panel, and State says Waking until it comes online.',
    'This server sends the wake-up on its own network. For a computer on another network, an online computer there passes it on.',
    'Clients from 1.1.195 send their network cards. The computer panel lists them under Network with whether Windows lets the card wake it, and MAC address is under Columns.',
    'New built-in script Turn on Wake-on-LAN sets the Windows side and turns off Fast startup. The BIOS has to allow it too.']],
  ['1.1.194', [
    'Windows updates on Devices lists computers now, like Computers: how many updates each is missing, if it needs a restart, when it last checked and the latest update it installed.',
    'Install updates and Check now work on the ticked computers. With none ticked, Install updates goes to every computer missing updates and Check now to all of them.',
    'The squares behind sign-in drift fast enough to see now, and there are fewer of them.']],
  ['1.1.193', [
    'Built-in scripts: 16 of them, such as Clear a stuck print queue, Who is signed in, Uptime and Disk health, sit in the library for anyone to run, use in a workflow or duplicate. They can not be changed or deleted.',
    'Run a script lists Your scripts, Built-in and Type one now. Edit a copy of any script, save one you typed to the library, and test it on one computer first to see what it wrote, right in the window.']],
  ['1.1.192', [
    'Printer kinds read WSD, TCP/IP, LPR, IPP, Shared, Universal Print, Virtual or Local.']],
  ['1.1.191', [
    'After an update, the opening screen says Updated to and the version in a small pill, instead of a card with the whole note. The notes are under What is new.']],
  ['1.1.190', [
    'Printers on Devices. Each computer has a Printers tab, and Browse has a Printers list. Add a printer by IP address, TCP/IP port, LPR, a shared printer or a device address, to one computer or to ticked computers from Actions. Remove one or print a test page from its row. Universal Print printers show too. Clients send their printers from 1.1.190 on.',
    'The key icon sits in the middle of its square, and the arrows and chips on Administrators line up.']],
  ['1.1.189', [
    'The opening screen plays in full only after you sign in or after an update. A refresh opens straight away, and only shows the flask if loading takes a moment.']],
  ['1.1.188', [
    'The opening screen now plays like the mockup every time the console opens: the flask fills one step at a time even when everything loads at once.',
    'The side panel has a soft, close shadow instead of the wide dark smear over the page.']],
  ['1.1.187', [
    'A new opening screen while the console loads: your lab name under the flask, which fills up as your links, sensors, devices and updates load, with what each one found. After an update it also shows what is new in that version.']],
  ['1.1.186', [
    'Devices shows a Client column with each computer client version (amber when it is older than the server), or Not installed for this server without the client.']],
  ['1.1.185', [
    'This server can be a full row in Devices. Open it and click Install the client here: the server puts the client on itself and approves it, so it gets software, Windows updates, scripts, jobs and the tick box like the other computers.']],
  ['1.1.184', [
    'If your role can only see updates, Overview and Settings no longer say a new version is ready to install with nothing to click. They say it is out and how it gets installed: by an admin, or by itself when nobody is using Rabbid Lab.',
    'WMI query: picking a built-in query fills in the query box and waits for Run instead of running straight away. Examples is now called Built-in queries.',
    'Long names in the side panel, like DNSServerSearchOrder on a WMI row, no longer run into their values.']],
  ['1.1.183', [
    'Local accounts moved into Devices. Click a computer and open its Accounts tab to see its local accounts and everyone in its Administrators group, domain users and groups included. You can add people to the group or take them out there.',
    'New Local admins list on Devices: who is an administrator of each computer, with domain groups opened up into people. This server has its own row in Devices now.']],
  ['1.1.182', [
    'A new version shows up sooner. Opening a Rabbid Lab page now asks GitHub, unless that was done in the last minute. While a page stays open it asks again every minute on Rabbid Lab Dev and every 5 minutes otherwise. Before, only the sign-in page, Check for updates and a check every 12 hours did.']],
  ['1.1.181', [
    'Find on the section pages is back to its normal height and lines up with the tab beside it: its top with the top of the tab, its bottom on the tab underline.']],
  ['1.1.180', [
    'Find on Active Directory, Domain health, Org chart, Attribute browser and Devices fills the height of the tabs beside it: its top lines up with the tabs and buttons, and its bottom sits on the line under them.']],
  ['1.1.179', [
    'Every open page shows the full update window while Rabbid Lab updates, with the same progress, not only the page Install was clicked on. You will see it from the update after this one.',
    'Find on Active Directory, Domain health, Org chart, Attribute browser and Devices sits level with the tabs beside it.']],
  ['1.1.178', [
    'Domain health has the Browse heading under Find like the other Active Directory pages, so its list no longer sits right under the Find box.']],
  ['1.1.177', [
    'Tables show one thing per column. AD audit has the date and time on one line, and Type and Changed by as their own columns. The operating system version, logon names and usernames have their own columns too, under Columns.',
    'On Devices, a computer whose client is being uninstalled says so in the State column instead of under its name.']],
  ['1.1.176', [
    'The row whose side panel is open no longer has an orange line down its left edge; it just turns a little darker. The wiki tips lost their orange edge too.']],
  ['1.1.175', [
    'An update that installs by itself shows the full update window on every open page. When someone clicks Install now, their page shows the window and other pages show a short note.']],
  ['1.1.174', [
    'Rabbid Lab signs people out after 30 minutes without a click, key press or scroll, even with the page left open. A minute before, it asks if you are still there.',
    'Change how long, or turn it off, in Settings > Sign-in. The activity log says when someone was signed out for being idle.',
    'Signing in again takes you back to the page you were on.']],
  ['1.1.173', [
    'Devices has a WMI query page under Tools. Pick computers, type a query or pick an example, and the answer from each computer shows as a list you can sort, filter and export. Classes lists every namespace and class on a computer.',
    'WMI queries only read, need the new Query computers with WMI permission, and each one is in the activity log. Computers answer once their client is 1.1.173, which they update to by themselves.',
    'Devices lists have a Filter, the same one Active Directory has.']],
  ['1.1.172', [
    'The Attribute browser and the Org chart have their Find at the top of the list down the left, where the other Active Directory pages have it.',
    'The sign-in page no longer has Keep me signed in. A sign-in lasts while a Rabbid Lab page is open and ends a few minutes after the last one closes.',
    'The Devices columns go back to the new defaults once, for everyone, after this update.']],
  ['1.1.171', [
    'The Devices lists look like the Active Directory ones: no box around the grid, the computer name first with its icon, sorted by name, and the "shown" line only when a view or Find narrows the list.',
    'The Approve column only takes room while a computer is waiting, and Restart is off by default (it is still under Columns), so the list fits without scrolling sideways.']],
  ['1.1.170', [
    'Only the page you clicked Install on shows the update window and its progress. Other open pages show a small toast saying Rabbid Lab is updating, and reload when it is done.']],
  ['1.1.169', [
    'An update could fail over and over after the Start menu shortcut had been used to start the service: its small window, waiting for OK, kept the program files in use. Setup now ends anything still running from the program folder before it copies files, and that window closes by itself once the service is running.',
    'An update that did not install says so, with the reason from Setup, where the page used to just offer it again.']],
  ['1.1.168', [
    'Devices can do things on computers now. Tick computers and click Actions, or open one computer: run a script, install Windows updates or restart. Scripts are PowerShell or Command and run as SYSTEM.',
    'Scripts, Jobs and Workflows are new lists under Devices. Scripts is the library, with examples to start from. Jobs shows every run, each computer and what the script wrote there. Workflows run steps by themselves, on a schedule or when something happens to a computer.',
    'Before anything runs or is saved you confirm it is you: a code from your authenticator app, or your password without MFA. It is asked again after 10 minutes. Four new permissions under Devices decide who can do what, and Group Policy can turn scripts off on a computer.',
    'Updating: every open page hears the update start at the same moment and shows the same progress, whichever page clicked Install. The server also stops in a few seconds to install, where it could take half a minute.',
    'Devices moved from Config to Lab in the menu. A computer needs client 1.1.168 to take jobs.']],
  ['1.1.167', [
    'Hints stay hidden while a mouse button is held, so Drag to resize no longer pops up while you drag a column edge. A hint also stays away from something you just clicked until the pointer leaves it.']],
  ['1.1.166', [
    'The hint on the version number in the top bar says Installed version.']],
  ['1.1.165', [
    'Devices is laid out like Active Directory now: Computers, Software, Windows updates and Signed in now down the left, with views for computers that need updates, need a restart, are low on disk space or have an older client.',
    'Each computer reports its hardware, drives, installed software and Windows updates. Click a computer to see them, or open Software or Windows updates to see every computer that has one. A computer needs client 1.1.165 for this.',
    'Columns and Export are in the bar. Client, Address and Last seen are under Columns now, and Remove and Uninstall are in the panel that opens when you click a computer.']],
  ['1.1.164', [
    'Devices: the Windows version has a column of its own, next to the computer name, and no longer sits under it.']],
  ['1.1.163', [
    'After an update, open pages load the new version a little apart when many people are signed in, so the server is not asked for everything in the same second.']],
  ['1.1.162', [
    'An administrator at the computer can stop the client service again, as with Datto RMM. The block added in 1.1.160 is removed. Uninstalling still needs the uninstall code or an allowance from Rabbid Lab.',
    'The client icon sits under the arrow with the other tray icons again and is no longer pinned to the taskbar. The client service still makes sure it is running.']],
  ['1.1.161', [
    'Local accounts is worded the way Active Directory is: Disabled, Disable and Enable in place of Turned off, plus Password never expires, Last sign-in and This computer.']],
  ['1.1.160', [
    'While a computer is locked, the client service cannot be stopped, paused, disabled or deleted from the computer, and Windows starts it again if its process is ended. Allowing uninstall in Rabbid Lab, or entering the uninstall code, lifts that within a minute.']],
  ['1.1.159', [
    'Signed in now: the end of each row is an icon with a hint. A green tick marks the session you are in, and the others have a Sign out icon.']],
  ['1.1.158', [
    'Fixed the client icon not showing after a reinstall or an update. A copy of the icon program left running from the older install kept the new one from starting. The client service now ends that leftover and starts the installed one.']],
  ['1.1.157', [
    'The client icon is always on the taskbar. The client service starts it for anyone signed in to Windows who does not have one, so it shows right after an install or an update and comes back if it stops. Exit is gone from its menu.',
    'Uninstall now no longer leaves uninstalling allowed for the rest of the hour. A client installed again afterwards is locked from the start.',
    'A computer shows as Offline as soon as its client stops, not three minutes later, so the bar that offers the client shows straight after an uninstall.']],
  ['1.1.156', [
    'The bar that offers the client shows again on a computer whose client was uninstalled. It used to stay hidden for as long as the computer was still listed in Devices, even as Offline.']],
  ['1.1.155', [
    'Devices: clicking a computer opens it in a panel on the right, with its details, Approve or Remove, Allow for an hour, Uninstall now and its uninstall code. The Uninstall window is gone.',
    'The client turns on its own taskbar icon in Windows 11, so it shows next to the clock and not under the arrow.']],
  ['1.1.154', [
    'The uninstall code window no longer restarts the client service before uninstalling. That restart could leave Windows unable to remove the service, and the client would then not install again until the computer was restarted.']],
  ['1.1.153', [
    'The Devices and Signed in now tables are narrower, so they fit without a scrollbar and nothing on the right edge is cut off.']],
  ['1.1.152', [
    'Uninstall code: every computer has its own. Click Show next to Uninstall code in Devices, Uninstall, then enter it on the computer in the Rabbid Lab Client window to allow uninstalling for an hour. It works when the computer cannot reach this server.',
    'The uninstall lock releases by itself after 30 days without reaching the server, so nothing is stuck if the server is gone for good. Turn that off in Settings, Devices.',
    'A locked computer can no longer be connected to a different server until it is unlocked.',
    'Showing an uninstall code and using one are both in the activity log. Using one is also in the Windows event log on that computer.',
    'Addresses on Devices and Signed in now read as plain IPv4, and this server shows as This server.',
    'Two pages open on the console now show the same progress while an update installs.']],
  ['1.1.151', [
    'The Windows client is reworded in plain English: both of its windows, the tray menu, the installer messages and the Group Policy help.',
    'The Connect this computer window matches the rest of the client now, with the dark buttons and a dark address box.',
    'Let in is called Approve, on the Devices page, in the wiki and in the activity log, so the console and the client use the same word. The setting is now Require approval for new computers.']],
  ['1.1.150', [
    'Connecting a computer through an address you added works now. The client knows the server by its public key, so every address is right, and it stays right when a certificate is made again.',
    'In a domain, an added address in that domain gets a certificate signed by a certificate authority made for this install, which can sign only for names in the domain. Trust it once on other computers and the browser warning is gone: Settings, Console address has the download and a certutil line for every domain computer.',
    'The Connect this computer window no longer cuts off its buttons, and it says why when it cannot connect.']],
  ['1.1.149', [
    'Seats is called Devices now, in the console, the wiki and the Windows client. Only the name changed: same page, same permissions, same addresses.',
    'The bar shown on a computer that has not joined says it is not connected yet.']],
  ['1.1.148', [
    'Multi-factor authentication (MFA): signing in can take a 6-digit code from an authenticator app after the password. Turn it on for yourself in Settings, Account.',
    'A role can require MFA, with the Require MFA switch on its Display tab. People in it set it up at their next sign-in, and anyone signed in without a code is signed out.',
    'Lost phone: someone with the new Reset MFA permission clears it from the person in Roles and people, or run RabbidLab.Server --reset-mfa username on the server.']],
  ['1.1.147', [
    'The side panel opens under the top bar now, not over it.']],
  ['1.1.146', [
    'Change users, groups and computers is now four permissions: reset passwords and unlock, turn accounts off and on, change group membership, and edit properties. Roles that had it keep all four.',
    'A role can have a scope. Add OUs under Active Directory on its Permissions tab and its Active Directory permissions only work there. People in it only see those OUs, and Domain health, AD audit, Recycle Bin and the Attribute browser are hidden for them.',
    'Nobody can change an account or group that is in a role above their own, so a password reset or a group change can no longer hand someone a higher role.']],
  ['1.1.145', [
    'The squares are gone from the banners on Links, Sensors and Domain health. Every banner has the same still tiles as Overview.',
    'Icon layout is gone from Settings, Links, since it only placed those squares.']],
  ['1.1.144', [
    'Every banner is the same height now, Overview, Links, Sensors and the directory pages alike, with the numbers along the bottom in the same place.']],
  ['1.1.143', [
    'Active Directory and Domain health have the same banner as Overview, Links and Sensors: the page name, a line on what is open, its numbers, and squares on the right. Org chart and the Attribute browser share it.',
    'On Domain health the squares are the checks, red where one is not as recommended and amber where one is worth a look. Click one to open it in the side panel.']],
  ['1.1.142', [
    'Domain settings is now Domain health, with about 30 new checks taken from PingCastle, Defender for Identity and Microsoft guidance: accounts with no password needed, admins outside Protected Users, Kerberoastable admins, stale users and computers, old Windows, LAPS coverage, backups, AD CS templates, trusts and DNS zones.',
    'Each check lists what it found in the side panel. Tick the ones to change and fix them right there (require a password, mark sensitive, turn off DES, disable and so on), or open one in its own page.',
    'Every Domain health area has its own icon, and the page banners are a bit shorter with a smaller title.']],
  ['1.1.141', [
    'Every row opens the side panel on the right now: AD audit, Recycle Bin, Local accounts and Roles and people too, with no more cards popping up beside the row. Clicking the open row again closes it.',
    'The AD audit panel has Open it to jump to that user, group or computer, and the Recycle Bin panel has Restore.']],
  ['1.1.140', [
    'The Active Directory toolbar has a Refresh button that reads the open list again, with the flask while it reads.',
    'Number boxes have the console own minus and plus instead of the browser spinner, and on or off domain settings are an On and Off choice you then save.']],
  ['1.1.139', [
    'The Attribute browser has a find box over its folders that finds any user, group, computer or OU by name across the domain, with where each one is. Click one to open it; the matches stay until the box is cleared.']],
  ['1.1.138', [
    'Domain settings open in the side panel like Users do. Password and lockout rules, the machine account quota, Guest and the tombstone lifetime can be changed there, signed in as a domain admin for that change (not saved). Password and lockout rules go into the Default Domain Policy, as Group Policy Management does.',
    'Settings that are not changed from here, like the functional levels and krbtgt, say how they are changed instead, and People in Domain Admins opens the group.']],
  ['1.1.137', [
    'The pick window keeps its size while you type in Find. When nothing matches it says so, with the count and a Clear the find button, and Tick all shown greys out instead of disappearing.']],
  ['1.1.136', [
    'Add to groups, Add members, Remove and Copy list everyone to pick from with a tick each, like NorthStack AD: find to narrow it, Tick all shown, and a count of what is ticked. Groups they are already in, and members a group already has, are left out.']],
  ['1.1.135', [
    'Sensors Rows view uses the same table as everything else, so it sorts by a heading and has the Columns menu with Compact and Relaxed rows.',
    'Every table can move a column by dragging its heading onto another one. Reset in Columns puts the order back too.']],
  ['1.1.134', [
    'Every table works like the Users list now: Domain settings, AD audit, Recycle Bin, the Attribute browser, Seats and Signed in now all sort by a heading, resize and fit columns, pick columns and switch between Compact and Relaxed rows.',
    'Hints and tables each come from one shared file now, so they look and behave the same everywhere.']],
  ['1.1.133', [
    'Domain settings has its own place in the left menu under Directory, with its own red dot, instead of sitting in the Active Directory list.']],
  ['1.1.132', [
    'Filter is just the funnel icon now, with its count and the clear button beside it.']],
  ['1.1.131', [
    'Hints are the consoles own dark box now and show after a quarter of a second, not the slow grey browser one. A hint that only repeats text you can already read stays hidden.',
    'Active Directory has its own Directory heading in the left menu. Tick boxes are dark with an orange tick instead of white boxes.',
    'Filter: a new condition starts blank, yes or no fields can be is or is not, and a Clear filter button sits on the end of Filter while one is on.']],
  ['1.1.130', [
    'The side panel no longer blocks the page: the list stays usable and clicking another row opens it in the panel. Each section has its own actions (Move, Rename, Set expiration, Reset password, Edit) and the password and security settings are switches. Protected and built-in accounts and groups can be changed too, with Active Directory refusing what is not allowed; only the password and sign-in of Rabbid Labs own account, and moving, disabling or deleting a domain controller, stay off.']],
  ['1.1.129', [
    'More room between columns, with each line in the middle of it, clear of the names on both sides. The orange look of a line you are dragging no longer sticks on every line after a resize.']],
  ['1.1.128', [
    'The column headings sit on their own band with a line between every column, so you can see where each one starts and stops. The line turns orange when you grab it to resize.']],
  ['1.1.127', [
    'Columns has a sliders icon instead of the one that looked like a pause button.']],
  ['1.1.126', [
    'Clicking a user, group or computer opens it in a panel from the right, with its details, groups and everyday actions. The list has compact rows by default (Relaxed is under Columns), columns keep to their width and end in dots, and double-clicking a column edge fits it. Users, groups and computers each have their own default OU in settings, and Computers has New computer.']],
  ['1.1.125', [
    'Users, Groups and Computers have Filter, Columns and Actions in the toolbar. Filter keeps rows that match your conditions, Columns picks what shows, column names sort, and their edges drag to resize. Actions shows how many are ticked. The rows and tiles switch and the filters down the left are gone, and Name shows just the name.']],
  ['1.1.124', [
    'With rows ticked, the column headings turn into how many are selected, Clear selection and Actions, instead of a bar above the list. The list no longer moves down when you tick something.']],
  ['1.1.123', [
    'The Actions menu on Users, Groups and Computers is tidier. It only lists what applies, a category with one thing in it is just that thing, and what was left out is one short line under the heading.']],
  ['1.1.122', [
    'OUs and containers show a folder in the Attribute browser, AD audit and Recycle Bin instead of the list icon. The Value column in the Attribute browser no longer squashes in a narrow window.']],
  ['1.1.121', [
    'Groups and Computers get the same tick boxes, Actions, dots and right-click menu as Users. Groups have Members (add, remove, copy) and Member of; computers have Account and Groups; both can be edited and moved. Copying group membership works on all three. The Needs a look cards are gone.']],
  ['1.1.120', [
    'Users can be selected and changed together. Tick them and click Actions, or use the dots or right-click on a row, for one menu: enable, unlock, expiration, password options, groups, security flags, edit properties, rename, move and delete.']],
  ['1.1.119', [
    'Setup starts with the license agreement, the MIT License, and Next waits for I accept. Quiet installs need /acceptlicense, and an update skips the page when the license has not changed.']],
  ['1.1.118', [
    'Use one I have has a Browse button beside the account box: your OUs down the left and the accounts in the one you pick on the right, or Find an account across the domain. Pick one and Use this account fills it in.']],
  ['1.1.117', [
    'Setting up the service account starts with a Choose step: two cards, Create a new one or Use one I have, the one picked outlined. The two buttons that sat across the top are gone.']],
  ['1.1.116', [
    'Service account, Use one I have: type the account, or pick it from Active Directory as you type. The list is read as this server itself, so it needs no login, and leaves out the accounts AD and Exchange keep for themselves. The steps on the left sit closer to their names.']],
  ['1.1.115', [
    'The Attribute browser edits like ADSI Edit: every attribute an object can have with its type, Hide empty, and a menu on each one to Edit, Clear value or copy it, plus Copy DN and Export CSV. Editing takes the new Edit attributes permission and goes in the Activity log. Pick an OU shows what is inside while the service account is being set up, using the login typed there, and messages say Rabbid Lab rather than the lab name.']],
  ['1.1.114', [
    'Pick an OU shows what is in the place picked: its users, groups, computers and OUs, counted and listed. It lists every OU and container that Active Directory Users and Computers shows, and Builtin, ForeignSecurityPrincipals and Domain Controllers show dimmed with why nothing new can go in them.']],
  ['1.1.113', [
    'Your lab name shows in the top bar, the big title on Overview and the browser tab. Sentences about the app, like updates, the client and how links are checked, say Rabbid Lab again.']],
  ['1.1.112', [
    'A toast that is showing moves with the page when the window is resized. Add a link says Single link and Bulk add, and its first line says what fills in from the site.']],
  ['1.1.111', [
    'Add an address shows whether a name works on the Full name box, with a tick or a warning and one short line under it. Port and firewall show plain values, and the certificate for added addresses only shows while there are some.']],
  ['1.1.110', [
    'Settings, Console address is tidied up: an icon on every row, Copy, Download and Remove as icon buttons that line up, and Self-signed and Allowed as coloured tags. Add an address is a plus in the Addresses heading.']],
  ['1.1.109', [
    'The first toast no longer slides in from the side, and the update window no longer jumps when it turns green. Update automatically no longer says the lab is stopped during an update.']],
  ['1.1.108', [
    'The eye and Reset in the Toasts heading are one button split in two.']],
  ['1.1.107', [
    'The Reset buttons in Settings, Appearance are narrower.']],
  ['1.1.106', [
    'The toast Test button is now an eye next to Reset in the Toasts heading.']],
  ['1.1.105', [
    'Settings, Appearance, Toasts has a Test button that shows a toast with your settings.']],
  ['1.1.104', [
    'New update window: the flask in a ring that fills up, the old and new version, and the steps as joined dots with icons that turn into ticks. It says Rabbid Lab is stopped while it installs, not that the server is offline, and the last step is Restarting.']],
  ['1.1.103', [
    'Drop-downs open below the box again. They go above only when there is no room under it.']],
  ['1.1.102', [
    'Settings, Appearance lines up: every control sits in one column with Reset in its own column next to it. Page width, toast Style and Show for are drop-downs now.']],
  ['1.1.101', [
    'Your roles have a row of their own in Settings, Account, with Open for Roles and people on the next row. The side menus keep room for their scroll bar, so the text no longer shifts when it shows.']],
  ['1.1.100', [
    'Settings, Account is two sections: Account info with your roles in it, and Where you are signed in, where this browser has its own Sign out. Buttons down the right of settings rows are all one width.']],
  ['1.1.99', [
    'See it as a role is now Role preview: Preview as a role, and the bar at the top says Previewing as.']],
  ['1.1.98', [
    'Where toasts show, in Settings, Appearance, is a drop-down instead of six pictures.']],
  ['1.1.97', [
    'Alert types: named ways to alert, such as Default or Critical, each with when it alerts and where it sends. They are at the top of Settings, Alert rules.',
    'A sensor or a watched link picks its Alert type from a drop-down, or Do not alert. New alert type at the bottom of the list makes one on the spot.',
    'Watching links ticked on Links gives them the alert type picked in the bar.',
    'Your sensors were given alert types that match how they alerted before. The Its own and The rule choice, Send to on sensors, and Use these alerts on other sensors are gone.']],
  ['1.1.96', [
    'The line under the Settings title is gone.']],
  ['1.1.95', [
    'Settings has a new Alerts heading with three pages: Alert rules, Notifications and Alert history.',
    'Alert rules set every kind of alert in one place: a sensor or a watched link going down, a certificate close to expiring, a pool or drive running low, a failing fan, power supply or disk, a computer that stops checking in, an update that is ready or did not install, and sign-ins that keep failing. Each goes to the notifications you pick.',
    'Sensors and watched links follow their rule unless you give them times of their own, so changing the rule changes them all. Make them follow it puts the rest back on the rule.',
    'Quiet hours hold alerts until they are over, then send whatever is still wrong. Down alerts can still go straight away.',
    'Every notification has a name, and email is one kind like Discord or ntfy, so there can be more than one. Gmail needs only the address and an app password, and other mail servers can use SSL/TLS on port 465.',
    'Send to on a sensor or a link is a drop-down of your notifications by name.',
    'Alert history lists every alert, where it went, and whether it got there.',
    'Your email setup moved into a notification called Email, so your sensors keep sending to it.']],
  ['1.1.94', [
    'Sensors says Sensors at the top, like Links, with how they are doing on the line under it. The Notifications button is now a cogwheel menu with Sensors settings and Notifications.']],
  ['1.1.93', [
    'While the console starts, Loading and its flask cover the whole window, top bar and menu included, instead of only the page area.']],
  ['1.1.92', [
    'The cogwheel at the top of Links opens a small menu: Links settings, Export links and Import links. The two file icons beside it are gone.']],
  ['1.1.91', [
    'Export and import is gone from Settings, Links. The two icons at the top of Links do the same thing.']],
  ['1.1.90', [
    'Export and Import at the top of Links have file icons with an arrow going out and coming in, instead of download and upload arrows.']],
  ['1.1.89', [
    'The settings, Export and Import buttons at the top of Links show a short hint in the console style instead of the browser tooltip.']],
  ['1.1.88', [
    'Export and Import moved off the Links toolbar to small icon buttons beside the gear at the top of Links.']],
  ['1.1.87', [
    'Export and Import are on the Links toolbar too, beside Refresh icons.',
    'The red dot beside Links in the menu now clears by itself once a link is back, without opening Links.',
    'Sensor graphs no longer draw a red dashed line for checks that got no reply. The line just stops there, and stays green while the sensor is down.',
    'Web page sensors make a new connection for every check, so the reply time is the same kind of number each time instead of jumping between about 1 ms and 8 ms.']],
  ['1.1.86', [
    'Watch links moved off the Links toolbar. It is now Pick links in Settings, Links, under Heartbeat, and opens Links ready to tick.',
    'Sensor cards lost the coloured bar beside the graph.']],
  ['1.1.85', [
    'Sensor cards have a new look, like the alert banners: the icon of the link a sensor watches (or one for its kind) with a badge for how it is, a tag when it is down, warning, paused or new, one line, and its last hour under that.',
    'Server, storage, vCenter and UPS sensors show their parts on the card: power supplies, fans, temperature, disks, pools, free space, battery. Certificates and drives show a bar of what is left.',
    'The banner squares and the table use the same icons instead of letters.']],
  ['1.1.84', [
    'Alerts have a new look in Discord, Slack, Teams and ntfy: a banner for the state (down, back up, warning, test, several down), a bold title and one line, then short sections with an emoji heading and bullets.',
    'In Discord the times show in your own time zone. If Discord refuses the new layout, the same alert goes as an embed.']],
  ['1.1.83', [
    'Watch links on Links: tick the links to watch (or Tick all in a group), pick when to alert and where, and each gets a sensor. Untick one to stop watching it.',
    'A watched link has a small eye beside its dot, and the banner counts them.']],
  ['1.1.82', [
    'On for new sensors in Add a channel is a settings row with the switch on the right.']],
  ['1.1.81', [
    'Settings, Console address has Add an address: a name of your own, such as lab. With a domain controller it adds the alias in DNS too, with an account you type once and is not saved. Not in a domain, it shows the record to add on your router or Pi-hole.',
    'Added addresses get a certificate of their own, so the certificate of the console, which Seats trust, never changes. Remove takes an address and its alias out again.',
    'New permission: Add and remove console addresses.']],
  ['1.1.80', [
    'Settings, Updates is one page: no Status and Automatic updates sub-menu.']],
  ['1.1.79', [
    'Picking Email in Add a channel shows the mail server right there, so you can still switch to Discord or another kind.']],
  ['1.1.78', [
    'Send to shows the channels you have, then one Add a channel line. With no mail server yet, Email is one of the kinds in Add a channel. What you add from a sensor is ticked on it.']],
  ['1.1.77', [
    'Each sensor sets its own alerts: when, reminders while it stays down, and the all-clear. New sensors start with what is set in Settings, Sensors. The saved alert settings (Critical, Normal and so on) are gone; every sensor keeps the times it had.',
    'Use these alerts on other sensors copies the alerts of one sensor to others.',
    'Depends on: a sensor behind one that is down waits instead of alerting, and shows as Waiting.',
    'Pause for 15 minutes, an hour, 4 hours or until 8 tomorrow, and take what depends on it along.',
    'Send a test alert from a sensor, and Test on each channel in Settings, Notifications.',
    'Gather alerts: when several go down close together, one alert lists them all.',
    'Watch it on a link: a sensor checks it every minute and alerts like any other.',
    'Email settings is just the mail server now. Email is a channel like the rest in Settings, Notifications.',
    'Fixed dragging a sensor to another group wiping its settings.']],
  ['1.1.76', [
    'Dropdowns open as a dark list that matches the console, with the accent on the one picked, in Edge and Chrome.']],
  ['1.1.75', [
    'Alerts can go to Discord, Teams, Slack, ntfy or any webhook as well as email. Set channels up in Settings, Notifications, then tick them on each sensor.',
    'Add a sensor has Find a check, tags, Down after (how many misses count as down), the alert setting in plain words, and More: a certificate warning for web pages, alert when it answers instead, and how long to wait.',
    'Check now shows what it found right under the address.',
    'Fixed pausing a sensor losing its credentials, page text and own alert times.']],
  ['1.1.74', [
    'Settings, Appearance has Toasts: pick where they show, the style (Pill, Card, Glow or Square) and how long they stay. Just for you, in this browser.']],
  ['1.1.73', [
    'Toasts have a thin border in the accent colour.']],
  ['1.1.72', [
    'Sorting or dragging links no longer makes the group tools flash.']],
  ['1.1.71', [
    'The handle for moving a group is the four-arrow move icon.']],
  ['1.1.70', [
    'New icons for the view switch and for sort, rename and delete.']],
  ['1.1.69', [
    'The sort button on a group goes both ways: A to Z, then Z to A once it is in A to Z order. Its icon shows which way it will sort.']],
  ['1.1.68', [
    'You can drag links into place in the Links and Icons views too.',
    'Each group has a Sort A to Z button.',
    'The handle for moving a group is a grip now, not an arrow.']],
  ['1.1.67', [
    'Links view is tighter: one line per link, the address next to the name, and the same group headings as the other views.',
    'New Icons view on Links: an icon per link with the name under it.',
    'Refresh icons shows how it went in a toast instead of a line under the toolbar.']],
  ['1.1.66', [
    'Links has a third view: plain links in columns, with each address under its name.']],
  ['1.1.65', [
    'Your lab name from Appearance now shows everywhere: pages, sign-in, emails, messages and the wiki. Versions and updates still say Rabbid Lab.',
    'Fixed the Links banner icons drifting when the window is resized.']],
  ['1.1.64', [
    'Added Console address to Settings, with the addresses, certificate, port and firewall.',
    'Removed History from Updates. Past updates are in the Activity log.',
    'Overview and the sign-in page say Lab console instead of Homelab console.']],
  ['1.1.63', [
    'Dev now says Rabbid Lab on screen. The DEV tag marks the dev build.',
    'Fixed blurry icons in the Links banner.']],
  ['1.1.62', [
    'Renamed Checks to Heartbeat in Links settings.']],
  ['1.1.61', [
    'Icon layout keeps Full rows, Depth, Groups and Mosaic. Network, Floor, Rain and Tilt are gone; a browser that had one of them picked goes back to Full rows.']],
  ['1.1.60', [
    'On a Centered layout the banner icons on Links and Sensors end at the right edge of the page column, in line with the list under them, instead of out at the edge of the window.']],
  ['1.1.59', [
    'Icon layout in Settings, Links has a new set of layouts for the banner squares, and the old ones are gone: Full rows (the default), Depth, Groups, Mosaic, Network, Floor, Rain and Tilt.',
    'Full rows lines the icons up in tidy columns against the right edge of the banner, in the order Links shows them. Groups puts a row for each group with its name, and Network gathers each group around a hub.']],
  ['1.1.58', [
    'TrueNAS gets its white logo on Links: its page only lists a black one, which could hardly be seen on a dark tile, and sets the white one by script for dark browsers. Press Refresh icons to bring the tile up to date.']],
  ['1.1.57', [
    'A link only turns red once a second check has failed too: before, one missed check could show red when the page asked again more than 30 seconds later, with no new check made.',
    'A link gets 8 seconds to connect and 10 to answer, up from 4 and 8: an iDRAC takes 1 to 5 seconds to answer, and some checks ran past the old 4 second limit while it was up.']],
  ['1.1.56', [
    'Netflix no longer turns amber or red while it is up, and Refresh icons no longer waits 8 seconds on it: Rabbid Lab resumed an earlier TLS session whenever it opened a second connection to a site, and Netflix never replies on a resumed session, so about every other read got no answer. Link checks, site lookups and web sensors now do a full TLS handshake on every new connection.']],
  ['1.1.55', [
    'The Refresh icons button on Links says what it does now when you hover over it: it reads every link again, where it used to say it only filled in what was missing.']],
  ['1.1.54', [
    'Refresh icons reads every link again, four at a time from the top: an icon from the site is brought up to date, an empty description is filled in, and a link on your network gets its IP. A picture of your own, No icon and descriptions you typed stay as they are.',
    'Connections to sites no longer fetch or check certificates online, which could hang; any certificate was already accepted, as homelab gear signs its own.']],
  ['1.1.53', [
    'Refresh icons gives each link 8 seconds at most, and once nothing is left to start it says which links it is waiting on.',
    'An old icon whose site does not answer during its one-time check is kept as it is and marked as checked, so a slow site is not read again on every refresh.']],
  ['1.1.52', [
    'Refresh icons starts links from the top of the page down, four at a time, without waiting on the slowest one in a group: a slow site only holds up its own place.',
    'The one-time check of an old icon only compares the icons the page lists, and an icon address that turns out to be a web page is not downloaded. Netflix took 9 seconds; it now takes under one.']],
  ['1.1.51', [
    'Rabbid Lab remembers where the icon of each link came from: the site, or a picture of your own.',
    'Icons saved before that are checked once by the next Refresh icons. One the site serves itself, such as the white Plex icon made for iPhones, gives way to the icon its browser tab shows; a picture of your own stays and is never changed.',
    'The site icon button in a link always reads the icon the site serves now, so any one link can be put right with a click.']],
  ['1.1.50', [
    'A link takes the icon its page shows in the browser tab, and only falls back to the phone home-screen icon when there is none. Plex shows its orange icon again, not the white one on black.',
    'Refresh icons only reads links with no icon or no description. A link with no IP line is not read again for that (Netflix was read on every refresh).',
    'Reading a site stops at the end of its head once that has its name or icon, so a big page such as Yahoo Finance is read 80 KB in, not 512 KB.',
    'Scatter keeps its arrangement when the banner changes size: the squares stretch with it rather than shuffling.',
    'Add a link: the find icon button can always be clicked. With no address yet it asks for one.',
    'Password managers no longer offer themselves on the Address box of a link.']],
  ['1.1.49', [
    'Rabbid Lab only recognises a product from the text of a page on your own network. Internet sites such as Hulu, Disney+ and Diffchecker were called a UniFi network console because their pages say unified; Refresh puts their own description back.',
    'More icons are found. A big .ico is cut down to its largest picture that fits, or the same file as .svg or .png is used (Pelican), and an internet site that turns readers away (Warcraft Logs) gets its icon from the DuckDuckGo icon service. Nothing on your network is ever sent there.',
    'An internet site is no longer named after its server in reverse DNS when its page says nothing (DirecTV came out as a104-71-143-157).',
    'Refresh icons goes from the top of Links to the bottom, one group at a time.',
    'A link that does not answer says why, on its dot, its square and the Down now card: it refused the connection, no answer within 8 seconds, and so on.',
    'In a link, the site icon button can always be clicked: it reads the icon of the site when the link does not have it yet.',
    'Lighter on the server and the page: an icon that says it is too big is not downloaded, Refresh does not read every link again when it is done, and the banner redraws once a frame at most.']],
  ['1.1.48', [
    'Refresh icons on Links goes link by link, four at a time: each tile shows the flask while its site is read, then takes its new icon and description as soon as they are found, and its square in the banner does too.',
    'iDRAC icons are found. An iDRAC 8 sends its front page on by script and keeps its icon in its images folder, so when a page lists no icon that works Rabbid Lab looks in the usual places too, and passes over an empty one.']],
  ['1.1.47', [
    'Links has Refresh icons beside New group: the same refresh as Settings, Links, with how far along it is at the top of the list and what it filled in under the tools when it is done.']],
  ['1.1.46', [
    'Settings, Links, Icons and descriptions has Refresh. It reads the site of each link again, four at a time, and fills in an icon where a link shows its letter, a description where it has none, and its IP when that is on your network. Icons and descriptions you set stay as they are.',
    'Over 40 links or sensors, the banner grid uses the whole right of the banner, with squares big enough to show their letter or icon. A down one stays its size, red with a thin ring.',
    'The Down now card only takes room in the banner while the squares still fit beside it, and nothing sits on top of it. When they do not fit, it steps aside and the line under the title still says what is down.',
    'A down square has a smaller ring and glow, so they no longer spill over the squares around it.']],
  ['1.1.45', [
    'The squares on Links and Sensors pulse each time they are checked, a quick swell and a ring going out, in place of a beat on a timer. Links are checked together, so their pulses spread over a moment.',
    'Every square in the banner can be clicked. The banner text, buttons and stats ran the full width and covered the squares beside them.',
    'The glow behind the banners fades out smoothly at any window width, with no edge to it.']],
  ['1.1.44', [
    'Every setting under Appearance has Reset: the lab name, icon, accent colour and layout each go back to the default. Reset is greyed out while the setting is already the default.']],
  ['1.1.43', [
    'The service account window has its steps down the left: Sign in, Account, Review. A step already done opens again from the side, and every row on Review has Change.',
    'What the service account can manage starts as the whole domain and sits on Review, with Change to limit it to one OU, in place of a step of its own.',
    'Every OU list has Browse beside it. The OUs open the way Settings lists its pages, with a search, and the one picked shows its path and distinguished name.',
    'The account menu shows your roles and how you signed in, then Your account, Where you are signed in, Appearance and Sign out. Change your password is there for Rabbid Lab accounts.',
    'Settings, Account lists where you are signed in, with Sign out for each other browser, and Change your password for Rabbid Lab accounts. Changing it signs you out everywhere.']],
  ['1.1.42', [
    'With no service account set up, the cover on Active Directory, Org chart and Attribute browser dims the whole page, the title included, not only the part under it.']],
  ['1.1.41', [
    'Fixed: the page could not read whether Developer tools are on, or the lab name, icon and accent colour, from the server. The server refused both reads, so the Developer tools switch showed Off with an error under it, and the look only came from what the browser remembered.']],
  ['1.1.40', [
    'One shortcut in the Start menu, named for the product, in place of the folder with Start, Stop and Restart. It checks Rabbid Lab is answering, starts the service if it is not (Windows asks for permission), then opens the console in the browser.',
    'The desktop shortcut does the same. The old Start menu folder and the old desktop shortcut are removed by the update.']],
  ['1.1.39', [
    'While a page loads, grey placeholders the shape of what is coming pulse where the content will be: tiles on Links and Sensors, rows on Seats, Roles and people, Active Directory, Local accounts, the Activity log and the lists in Settings, and blocks for the numbers in the banners.',
    'The lines that said Reading and Asking on Active Directory and Local accounts are gone; the placeholders say it. The flask still shows for things you start, like signing in, saving, importing and updating.']],
  ['1.1.38', [
    'Rabbid Lab Dev shows as Rabbid Lab with the DEV tag in the top bar and on the sign-in page, not Rabbid Lab Dev and the tag.']],
  ['1.1.37', [
    'The bar over the Activity log lines up: the find box, the person list, the day buttons and Export are all the same height and sit on one line. A long name no longer stretches the person list.']],
  ['1.1.36', [
    'The accent colour is on from the first moment the page shows, so a reload or an update no longer starts in orange. The look is kept in the browser as well as on the server.',
    'The accent now colours everything: the flask and its foam, the dot in the logo, the browser tab icon, the glow behind the banners, and the borders and tints that were still orange.',
    'The sign-in page wears the lab name, icon and accent too.',
    'Tidied up: the colour code is in one place for the console and the sign-in page, rules written twice in the stylesheet are merged, and unused styles are gone. On a phone, the banner sides are back to their narrow padding.']],
  ['1.1.35', [
    'Setting up the service account shows the flask while it signs in and while it creates the account. A wrong username or password outlines both fields in red and selects the password to type again.',
    'Problems everywhere show as a red box with a warning sign. They were a line of grey text.',
    'The service account window says first how creating one works: sign in once with a domain admin login, Rabbid Lab uses it to create the account, and the credentials are not saved.']],
  ['1.1.34', [
    'The Developer tools switch in Settings, Developer just says it turns on a few developer-only options.']],
  ['1.1.33', [
    'Banner squares moved from Settings, Appearance to Settings, Links, as Icon layout, with its own entry in the Links menu. It sets how the link icons sit in the banner on Links; Sensors keeps them evenly spread.']],
  ['1.1.32', [
    'A page you jump to from another one has a Back link over its title, naming where you came from: the gear on Links opens Settings with Back to Links, a card on Overview opens What is new with Back to Overview. Going somewhere with the sidebar has no Back link, and going back takes it away.']],
  ['1.1.31', [
    'The version in the top bar looks like the shortcuts beside it: a tag icon and plain grey text, with no box around it.']],
  ['1.1.30', [
    'The flask that shows while the page loads is bigger, and the top bar shortcuts wait until the page has loaded instead of filling in one by one.',
    'The footer with the version and the GitHub link is gone. The version is at the start of the shortcuts in the top bar.']],
  ['1.1.29', [
    'GitHub in the top bar is plain purple text, the same purple as the links on the page, with no box around it.',
    'The update window no longer has the line about the page reloading, and it stays the same size from start to finish.']],
  ['1.1.28', [
    'Updates, Activity, What is new and GitHub moved from the Overview banner to the top bar, on every page. GitHub is purple so it stands out. In a narrow window they show as icons.',
    'The Overview banner is the same size as the ones on Links and Sensors.']],
  ['1.1.27', [
    'Describe known products in Settings, Links is now Auto-fill descriptions, with plainer help: Rabbid Lab recognises common gear like TrueNAS, iDRAC, ESXi and UniFi and fills in what it is.']],
  ['1.1.26', [
    'Overview is back the way it was in 1.1.24: its tiles sit where they did and its banner is its old height. Banner squares and the shorter banner are for Links and Sensors only.']],
  ['1.1.25', [
    'The banner at the top of Overview, Links and Sensors is shorter, 300 pixels.',
    'Banner squares in Settings, Appearance picks how the squares sit in those banners: Scatter, Even spread, Cluster, Tidy rows, Sweep, Wave, Ring, Arc, Steps, Stack or Spiral. Even spread is the default, and the pick is kept in this browser.',
    'Over 40 links or sensors, the squares line up in a straight grid, every one of them, and a down one still glows red where it sits. The squares keep clear of the Down now card.',
    'Old code the banners no longer used is gone.']],
  ['1.1.24', [
    'The row of Updates, Activity, What is new and GitHub buttons is back on the Overview banner. The New card stays gone.']],
  ['1.1.23', [
    'Overview no longer has the row of Updates, Activity, What is new and GitHub buttons, or the New card on the right of its banner. The news cards below still show what is new.']],
  ['1.1.22', [
    'The banner at the top of Overview, Links and Sensors is tighter: the line under the title, the buttons and the numbers sit closer together, and the banner is shorter. Nothing in it changed size.']],
  ['1.1.21', [
    'The Red accent is a true red now, not a pink one. A lab that picked the old red gets the new one by itself.']],
  ['1.1.20', [
    'The Activity log is built for a big lab: grouped by day, the same change made over and over folded into one row that opens, and 50 at a time with Show 50 more.',
    'Its sub-menu shows one kind: sign-ins, people and accounts, links and sensors, seats, or updates and settings. The bar finds a person, computer or change, picks a person, narrows to today, 7 days, 30 days or all, and to problems only.',
    'Export saves what the log shows as a CSV file for Excel.']],
  ['1.1.19', [
    'The update window shows how far along the update is as a percentage, the same as Settings, Updates behind it.']],
  ['1.1.18', [
    'Appearance no longer has a Sidebar section. The Collapse button at the foot of the sidebar still shrinks it to icons.']],
  ['1.1.17', [
    'Support info and About are under their own Help heading in Settings. Advanced has only Developer and shows in Rabbid Lab Dev only, without the extra Dev label.']],
  ['1.1.16', [
    'The footer with the version lines up with the page above it when pages are centered, instead of sitting off to one side.']],
  ['1.1.15', [
    'Settings has headings with their pages under them. Updates, Links, Sensors and Seats show a flask and have a sub-menu: the page shows all of its sections, and a sub-entry shows only that one.',
    'Settings pages are laid out like Discord: a big title, then each section with its settings as rows, the value, switch or button on the right.',
    'New pages: Account, See it as a role, Support info and About. Alert settings and saved credentials moved to Settings, Sensors, and New computers and the client install line to Settings, Seats.',
    'Appearance sets the lab name, its icon and the accent colour for everyone, with Layout and Sidebar just for you. A new permission, Change the lab name, icon and accent colour, decides who can change them.',
    'The full stop in the Rabbid Lab logo is square now, in the favicon, the sign-in page and the Windows icons too.']],
  ['1.1.14', [
    'Layout moved into the list down the left of Settings, under its own heading like filters: Pages, Centered or Full width, and Sidebar, names and icons or icons only. The Appearance page is gone.']],
  ['1.1.13', [
    'Pages no longer shift sideways when going between a long page and a short one: room for the scrollbar is always kept.']],
  ['1.1.12', [
    'Settings has every setting in one place, under You, Server and Advanced, with Find a setting on top: Appearance, Updates, Notifications, Links, Active Directory, Activity log, Developer in Dev builds, and About.',
    'Appearance picks the layout, Centered or Full width, and the sidebar, names and icons or icons only. Both are kept in this browser.',
    'Notifications shows the mail server and the alert settings, and sends a test email. The Email settings button on Sensors opens it.',
    'Links settings and the Active Directory service account moved into Settings. The gears on Links and Active Directory open their page there.',
    'Pages sit in a column in the middle unless Full width is picked. Active Directory and Settings list their pages down the left with brighter text and a bar down the open one.']],
  ['1.1.11', [
    'Settings is laid out like Active Directory: a big title across the top, its sections listed down the left under Server and Options headings, and the open one marked with an orange bar. Developer is under Options.',
    'In a narrow window, the section headings in Active Directory and Settings stay as words instead of turning into lines.']],
  ['1.1.10', [
    'Settings has Options in place of Developer. Developer tools are under its Developer heading, and Options is where new settings will go.']],
  ['1.1.9', [
    'The Developer tools test buttons moved into Add a link and Add a sensor, so the whole add can be watched: the address goes in, the site is read under the flask, the tile fills in, and then you add it.',
    'Add a link has a test link that answers and one that does not, and lists of 12 and 200 addresses with a few that do not answer and one already on Links. Add a sensor fills in a ping sensor that answers or goes down.',
    'Anything added from a test address goes away after 30 seconds. Test sensors are checked every 5 seconds and never email.']],
  ['1.1.8', [
    'Rabbid Lab Dev has Developer tools under Settings, Developer. Turned on, Links gets test buttons for a link, a link that is down and a list of 12, and Sensors for a sensor that answers and one that goes down. Each test goes away after 30 seconds, and test sensors never email.']],
  ['1.1.7', [
    'Add a link has a new layout: the form beside the tile as it will look on the page, filled in from the site as you paste the address, with the icon picked in a strip under the tile.',
    'Adding a list reads every address first, then shows what each one is in a table: found, no answer, or on Links already. Tick the ones to add; the table scrolls, so a list of 200 fits.']],
  ['1.1.6', [
    'The README is down to the features and how to install on Windows.']],
  ['1.1.5', [
    'Windows service and Disk space sensors check a computer in Seats through its Rabbid Lab client, which runs as SYSTEM, so they need no credentials. The client needs this version for them; it updates itself from the server.']],
  ['1.1.4', [
    'Alert rules became saved alert settings, kept in Email settings: name them, add your own, delete them, and star one as the default for new sensors. The Alert rules button is gone.',
    'A sensor picks saved alert settings by name, or Custom for times of its own, which can be saved by name for other sensors.']],
  ['1.1.3', [
    'SNMP sensors read switches, UPS units and printers over v2c or v3 (SHA authentication, AES privacy): uptime, a UPS battery and power, whether an interface is up, or any OID.',
    'Saved credentials can be a username and password, an API key, an SNMP community or an SNMPv3 user, and each sensor offers only the kind it takes.']],
  ['1.1.2', [
    'VMware sensors check vCenter or a standalone ESXi host: hosts connected, datastore free space and triggered alarms. A user with the Read-only role is enough.',
    'Alert rules has the same layout as Add a sensor: the four rules down the left with their colour and how many sensors use each, and the open rule beside them.']],
  ['1.1.1', [
    'Storage sensors check a TrueNAS (with an API key) or a Synology (with a DSM account): pool or volume health, disks, and free space, with a warning below 5, 10 or 20 percent free.']],
  ['1.1.0', [
    'Sensors can check server hardware over Redfish (iDRAC, iLO, Supermicro): overall health, power supplies, fans, temperature and disks. Pick which of them count.',
    'Credentials for sensors are saved once and picked for any sensor. Passwords are stored encrypted, never shown again, and deleted when no sensor uses them.',
    'For a device with a self-signed certificate, Rabbid Lab trusts the certificate seen at Check now and only sends credentials to that one.',
    'The Links page title says Links.']],
  ['1.0.9', [
    'Add a sensor has a new layout: the kinds of check are listed down the left, and each one shows only its own fields. Check now shows what it found in a card.',
    'Web page sensors can count as up only for a status from 200 to 399, or only when the page has some text on it.',
    'DNS lookup sensors can check that a name resolves to the address it should.',
    'Certificate sensors can warn at 14, 21, 30 or 60 days left.']],
  ['1.0.8', [
    'Links, Sensors and Active Directory switch between rows and tiles with two icons in one box, in place of the Cards and Grid buttons.']],
  ['1.0.7', [
    'The Active Directory setup card sits in the middle of the window and is sharp: no blur behind it and no shadow around it.']],
  ['1.0.6', [
    'Links recognises common homelab products, such as TrueNAS, iDRAC, ESXi, vCenter and UniFi, and writes a description for each. Links already there get theirs once, including ones that only had the description copied from the site. Descriptions typed by hand are not changed.',
    'Links settings has a checkbox to turn this off. Turning it off removes the descriptions Rabbid Lab wrote.',
    'A link that is down has a red border and a red tint on its tile.',
    'Fill in on Add a link shows the flask and the site it is reading, without the line of text under them.']],
  ['1.0.5', [
    'Active Directory has a new layout. A big title, then its pages down the left with Find over them and the views of the open page tucked under its entry. The open entry is marked with a bar and brighter words.',
    'Users, Groups and Computers can be narrowed from the left: by enabled or disabled, by when they last signed in, and by OU.',
    'Across the top of each list: its tabs (People and System accounts on Users), how it is sorted, rows or tiles, Export and New.',
    'What needs a look shows as cards over the list, such as Locked out or Expiring passwords, each with how many and who. Click one to see them.',
    'Each row of a list is a card of its own, and the list can be shown as tiles.']],
  ['1.0.4', [
    'With no service account set up yet, Active Directory shows that once, in a card over the whole section, in place of a card at the top of each of its pages.']],
  ['1.0.3', [
    'The pages of Active Directory are listed down the left of the page, under its title, and look like the rail beside them: Find, then Directory, Tools and the views of the page that is open. It was a boxed panel of its own.',
    'Dropdowns have the console arrow, set in from the edge, in place of the one the browser draws.']],
  ['1.0.2', [
    'Active Directory is one entry in the rail. It opens a rail of its own beside the page, with Users, Groups, Computers, Domain settings and the directory tools, and the views of the page that is open under them.']],
  ['1.0.1', [
    'Adding a list of links shows only how far along it is, such as Reading 3 of 14, with nothing under it.']],
  ['1.0.0', [
    'The first release. Rabbid Lab is a console for a homelab or a small office: it runs as a Windows service or in Docker, and you use it in a browser.',
    'Links: the sites in your lab as cards or a grid, in groups you can drag around, each with its own icon and a dot for whether it answers. Paste a list of addresses to add them in one go, open a whole group at once, and export or import the lot.',
    'Sensors: ping, port, web page, DNS and certificate checks on a timer, with email when something stays down.',
    'Active Directory: users, groups and computers with views for what needs a look, domain settings, an org chart, an attribute browser, an audit and the Recycle Bin.',
    'Seats and local accounts: a Windows client for every computer, installed by hand, with Group Policy or with Intune, and the Windows accounts on the server and on each seat.',
    'Roles and people: sign in with a local account or Active Directory, with roles that allow exactly the parts you pick and an activity log of every change.',
    'Updates come from GitHub, are checked against a release signature, and install from the console or by themselves.']],
];
// Per version: its date as in CHANGELOG.md and, for newer ones, its kind (feature, fix or update), a short title, and a screenshot in Assets/news for a feature. Used by the news cards on Overview and the What's new timeline. Every new version gets a line here.
const RELEASE_INFO = {
  '1.1.682': ['2027-01-01', 'update', 'Alerts in Discord with a small icon and a button', 'discord-alert.jpg'],
  '1.1.681': ['2027-01-01', 'feature', 'Add, remove and see the members of a group', 'members.jpg'],
  '1.1.680': ['2026-12-31', 'feature', 'Add a whole OU to a group, and right-click any row', 'place-picker.jpg'],
  '1.1.679': ['2026-12-31', 'fix', 'Alerts have their own pictures, and the right title'],
  '1.1.678': ['2026-12-31', 'update', 'Pick a time that fits, or a date from a calendar', 'date-box.jpg'],
  '1.1.677': ['2026-12-31', 'fix', 'The client uses far less memory and sees programs start sooner'],
  '1.1.676': ['2026-12-30', 'fix', 'The client guard has its own name in Task Manager'],
  '1.1.675': ['2026-12-30', 'feature', 'Activity: everything that happens in one list', 'activity-675.jpg'],
  '1.1.674': ['2026-12-30', 'update', 'The wiki has 18 new articles', 'wiki-printers.jpg'],
  '1.1.673': ['2026-12-30', 'fix', 'A see-through picture stays see-through', 'own-picture.jpg'],
  '1.1.672': ['2026-12-30', 'fix', 'Arrow keys work in every Actions menu', 'actions-menu.jpg'],
  '1.1.671': ['2026-12-30', 'fix', 'Jobs run on the night the clocks change', 'job-schedule.jpg'],
  '1.1.670': ['2026-12-30', 'update', 'The wiki matches the app again', 'wiki-checked.jpg'],
  '1.1.669': ['2026-12-30', 'fix', 'Settings search', 'settings-search-1-1-669.jpg'],
  '1.1.668': ['2026-12-29', 'fix', 'Console', 'console-1-1-668.jpg'],
  '1.1.667': ['2026-12-29', 'fix', 'Windows client', 'client-1-1-667.jpg'],
  '1.1.666': ['2026-12-29', 'fix', 'Setup and updates', 'setup-1-1-666.jpg'],
  '1.1.665': ['2026-12-29', 'update', 'Lists and search, faster and tidier', 'lists-1-1-665.jpg'],
  '1.1.664': ['2026-12-29', 'fix', 'Sign-in rewritten, with eleven fixes', 'signin664.jpg'],
  '1.1.663': ['2026-12-29', 'fix', 'Replaced certificates are no longer trusted', 'address663.jpg'],
  '1.1.662': ['2026-12-29', 'fix', 'Overview stays right while it is open', 'home662.jpg'],
  '1.1.661': ['2026-12-29', 'fix', 'Access rules keep working when you close the page', 'apps661.jpg'],
  '1.1.660': ['2026-12-29', 'fix', 'Bots say why they stopped, and keep up in busy servers', 'bots660.jpg'],
  '1.1.659': ['2026-12-29', 'fix', 'Roles and people stays up to date while you edit', 'roles659.jpg'],
  '1.1.658': ['2026-12-29', 'fix', 'Captures carry on after a dropped connection', 'imaging658.jpg'],
  '1.1.657': ['2026-12-29', 'fix', 'Microsoft cloud keeps itself up to date', 'cloudlive.jpg'],
  '1.1.656': ['2026-12-29', 'fix', 'Group Policy asks for a login once', 'gpologin.jpg'],
  '1.1.655': ['2026-12-29', 'fix', 'Network recognizes devices better', 'networktypes.jpg'],
  '1.1.654': ['2026-12-29', 'fix', 'The org chart opens with two managers in a loop', 'orgchart.jpg'],
  '1.1.653': ['2026-12-29', 'feature', 'Sensors shows the whole device', 'sensordevices.jpg'],
  '1.1.652': ['2026-12-29', 'fix', 'Selected users export in the order of the list', 'selectedusers.jpg'],
  '1.1.651': ['2026-12-29', 'update', 'The loading icon is back on a reload', 'reloadicon.jpg'],
  '1.1.650': ['2026-12-29', 'fix', 'A locked OU cannot be picked', 'oupick.jpg'],
  '1.1.649': ['2026-12-29', 'feature', 'Watched programs are blocked automatically', 'alarmactions.jpg'],
  '1.1.648': ['2026-12-29', 'update', 'Clicked rows are slate', 'slaterow.jpg'],
  '1.1.647': ['2026-12-29', 'fix', 'Undo happens once, even with two people', 'undoonce.jpg'],
  '1.1.646': ['2026-12-29', 'fix', 'The AD audit shows its list again', 'adaudit.jpg'],
  '1.1.645': ['2026-12-29', 'fix', 'Active Directory setup keeps a backup', 'adbackup.jpg'],
  '1.1.644': ['2026-12-29', 'update', 'Clicked rows are easy to see', 'clickedrow.jpg'],
  '1.1.643': ['2026-12-29', 'fix', 'Links and Admin portals', 'linkspages.jpg'],
  '1.1.642': ['2026-12-29', 'fix', 'Links refresh and import', 'linksserver.jpg'],
  '1.1.641': ['2026-12-29', 'update', 'Activity log reads less', 'activityserver.jpg'],
  '1.1.640': ['2026-12-29', 'fix', 'Activity reports cleaned up', 'reportpages.jpg'],
  '1.1.639': ['2026-12-29', 'fix', 'Alerts pages cleaned up', 'alertpages.jpg'],
  '1.1.638': ['2026-12-29', 'update', 'Reloads are quick', 'quickreload.jpg'],
  '1.1.637': ['2026-12-29', 'fix', 'Alerts keep trying until they arrive', 'alertsretry.jpg'],
  '1.1.636': ['2026-12-29', 'fix', 'Something to look at while it loads', 'reload.jpg'],
  '1.1.635': ['2026-12-29', 'fix', 'Sensors stay on their computer', 'sensoredit.jpg'],
  '1.1.634': ['2026-12-29', 'fix', 'No more missed sensor alerts', 'sensorfix.jpg'],
  '1.1.633': ['2026-12-29', 'fix', 'Safer jobs for people', 'person-run.jpg'],
  '1.1.632': ['2026-12-29', 'update', 'Jobs for people cleaned up', 'person-job.jpg'],
  '1.1.631': ['2026-12-29', 'update', 'Workflows cleaned up', 'workflow-page.jpg'],
  '1.1.630': ['2026-12-29', 'update', 'Fixes for the Queue and Jobs pages', 'jobs-pages.jpg'],
  '1.1.629': ['2026-12-29', 'update', 'Jobs and the Queue cleaned up', 'jobs-cleanup.jpg'],
  '1.1.628': ['2026-12-29', 'update', 'Device policies and printing cleaned up', 'policies-cleanup.jpg'],
  '1.1.627': ['2026-12-29', 'update', 'Waiting jobs are kept', 'waiting-jobs.jpg'],
  '1.1.626': ['2026-12-29', 'update', 'Large domains are read in full', 'large-domains.jpg'],
  '1.1.625': ['2026-12-29', 'update', 'Notes and Activity refresh by themselves', 'notes-live.jpg'],
  '1.1.624': ['2026-12-29', 'fix', 'Tools stay on the right computer', 'tools-drives.jpg'],
  '1.1.623': ['2026-12-29', 'fix', 'Blocked computers open the same way', 'network-blocked.jpg'],
  '1.1.622': ['2026-12-29', 'fix', 'Paused printers stay paused', 'print-queue.jpg'],
  '1.1.621': ['2026-12-29', 'fix', 'A faster Local admins', 'local-admins.jpg'],
  '1.1.620': ['2026-12-29', 'fix', 'Clear temp files from Overview', 'clear-temp.jpg'],
  '1.1.619': ['2026-12-29', 'fix', 'Actions on more lists', 'list-actions.jpg'],
  '1.1.618': ['2026-12-29', 'fix', 'New software keeps up with you', 'software-page.jpg'],
  '1.1.617': ['2026-12-29', 'feature', 'What your bot does, in a channel', 'bot-notify.jpg'],
  '1.1.616': ['2026-12-28', 'feature', 'A welcome channel for your Discord server', 'bot-welcome.jpg'],
  '1.1.615': ['2026-12-28', 'feature', 'Every page on your dashboard', 'every-part.jpg'],
  '1.1.614': ['2026-12-28', 'update', 'Preview as: the role, then the person', 'preview-roles.jpg'],
  '1.1.613': ['2026-12-28', 'fix', 'The background stays during an update', 'update-background.jpg'],
  '1.1.612': ['2026-12-28', 'feature', 'Named dashboards, and a real preview', 'overview-dashboards.jpg'],
  '1.1.611': ['2026-12-28', 'fix', 'One Actions button on Overview', 'overview-actions.jpg'],
  '1.1.610': ['2026-12-28', 'feature', 'An Overview you arrange yourself', 'your-overview.jpg'],
  '1.1.609': ['2026-12-28', 'update', 'New link cards, and an alert type made beside the link', 'links-alert.jpg'],
  '1.1.608': ['2026-12-28', 'update', 'Links in a list, and portals that open with a click', 'links-list.jpg'],
  '1.1.607': ['2026-12-28', 'update', 'No more banners', 'no-banners.jpg'],
  '1.1.606': ['2026-12-28', 'update', 'No more colored dots', 'no-dots.jpg'],
  '1.1.605': ['2026-12-28', 'update', 'Every alert in one list, with what to do', 'alerts-list.jpg'],
  '1.1.604': ['2026-12-28', 'update', 'See every computer before you restart', 'fix-window.jpg'],
  '1.1.603': ['2026-12-28', 'update', 'Windows in the gray of your lists', 'window-color.jpg'],
  '1.1.602': ['2026-12-28', 'feature', 'Alerts by day, beside Overview', 'overview-byday.jpg'],
  '1.1.601': ['2026-12-28', 'feature', 'Overview shows what needs you', 'overview-needs.jpg'],
  '1.1.600': ['2026-12-28', 'feature', 'An easier Honeypot page', 'honeypot-page.jpg'],
  '1.1.599': ['2026-12-27', 'feature', 'A Discord editor for rules and posts', 'discord-editor.jpg'],
  '1.1.598': ['2026-12-27', 'feature', 'Scan the network without a job', 'scan-now.jpg'],
  '1.1.597': ['2026-12-27', 'feature', 'A new Overview', 'overview.jpg'],
  '1.1.596': ['2026-12-27', 'feature', 'Import a company template', 'template-import.jpg'],
  '1.1.595': ['2026-12-27', 'feature', 'Write the honeypot message your way', 'honeypot-message.jpg'],
  '1.1.594': ['2026-12-27', 'update', 'A robot for Bots', 'bots-icon.jpg'],
  '1.1.593': ['2026-12-27', 'feature', 'A template for each kind of company', 'company-templates.jpg'],
  '1.1.592': ['2026-12-27', 'update', 'No more rings on the loading screen', 'loading-rings.jpg'],
  '1.1.591': ['2026-12-27', 'feature', 'The honeypot looks like a warning', 'honeypot-warning.jpg'],
  '1.1.590': ['2026-12-27', 'feature', 'Defaults for new and offboarded users', 'ad-defaults.jpg'],
  '1.1.589': ['2026-12-27', 'feature', 'A honeypot that changes every day', 'honeypot.jpg'],
  '1.1.588': ['2026-12-27', 'feature', 'Jobs for people', 'offboard-jobs.jpg'],
  '1.1.587': ['2026-12-27', 'feature', 'Workflows run jobs', 'workflow-jobs.jpg'],
  '1.1.586': ['2026-12-27', 'update', 'One list of workflows'],
  '1.1.585': ['2026-12-27', 'update', 'A tidier Queue', 'queue-words.jpg'],
  '1.1.584': ['2026-12-27', 'update', 'The sign-in card is glass again', 'signin-glass.jpg'],
  '1.1.583': ['2026-12-27', 'feature', 'The Queue: every job in one list', 'queue.jpg'],
  '1.1.582': ['2026-12-27', 'update', 'Solid windows, no more glass', 'solid.jpg'],
  '1.1.581': ['2026-12-26', 'feature', 'Jobs on any mix of groups and computers', 'jobplaces.jpg'],
  '1.1.580': ['2026-12-26', 'update', 'Microsoft cloud before it is connected'],
  '1.1.579': ['2026-12-26', 'update', 'A larger ring in the client window', 'clientring.jpg'],
  '1.1.578': ['2026-12-26', 'fix', 'Change group closes and moves', 'changegroup.jpg'],
  '1.1.577': ['2026-12-26', 'feature', 'Imaging installs Windows', 'reimage.jpg'],
  '1.1.576': ['2026-12-26', 'fix', 'The Light theme can be read again'],
  '1.1.575': ['2026-12-26', 'update', 'A countdown to the next attempt', 'countdown.jpg'],
  '1.1.574': ['2026-12-26', 'fix', 'One row for each computer', 'onerow.jpg'],
  '1.1.573': ['2026-12-25', 'feature', 'Three computers first', 'clientstages.jpg'],
  '1.1.571': ['2026-12-25', 'update', 'Fewer client updates', 'clientversion.jpg'],
  '1.1.570': ['2026-12-25', 'feature', 'Client updates can be undone', 'rollback.jpg'],
  '1.1.569': ['2026-12-25', 'update', 'One built-in script removed', 'scriptlist.jpg'],
  '1.1.568': ['2026-12-25', 'feature', 'Run a set of scripts', 'runscripts.jpg'],
  '1.1.567': ['2026-12-25', 'update', 'A simpler update screen', 'updating.jpg'],
  '1.1.566': ['2026-12-25', 'feature', 'Slack and Teams bots', 'whichbot.jpg'],
  '1.1.565': ['2026-12-25', 'feature', 'Discord bots', 'bots.jpg'],
  '1.1.564': ['2026-12-23', 'feature', 'Capture an image of Windows', 'images.jpg'],
  '1.1.563': ['2026-12-23', 'update', 'Boot media for old and new computers', 'bootcerts.jpg'],
  '1.1.562': ['2026-12-23', 'feature', 'Boot media for new computers', 'bootmedia.jpg'],
  '1.1.561': ['2026-12-23', 'update', 'Your name is hidden after an automatic sign-out', 'signedout.jpg'],
  '1.1.560': ['2026-12-22', 'update', 'Pick a timer for Restart and Shut down', 'timer.jpg'],
  '1.1.559': ['2026-12-22', 'update', 'Shut down immediately', 'shutdown.jpg'],
  '1.1.558': ['2026-12-21', 'feature', 'Install software', 'swinstall.jpg'],
  '1.1.557': ['2026-12-21', 'feature', 'Software groups', 'swgroups.jpg'],
  '1.1.556': ['2026-12-21', 'update', 'Standard names for headings and labels', 'headings.jpg'],
  '1.1.555': ['2026-12-20', 'update', 'Off and On boxes and tick boxes in place of the switch', 'onoff.jpg'],
  '1.1.554': ['2026-12-20', 'feature', 'Imaging: setups made of shared blocks of steps', 'imaging.jpg'],
  '1.1.553': ['2026-12-20', 'feature', 'Software: MSI, EXE and script packages on a page of their own', 'software.jpg'],
  '1.1.552': ['2026-12-19', 'feature', 'Script categories, with a level for each in a role', 'scriptcats.jpg'],
  '1.1.551': ['2026-12-19', 'feature', 'Name this install: your name on every computer', 'installname.jpg'],
  '1.1.550': ['2026-12-17', 'update', 'Windows are made of Tinted glass'],
  '1.1.549': ['2026-12-17', 'feature', 'Workflows have drafts and Publish', 'flowdraft.jpg'],
  '1.1.548': ['2026-12-17', 'update', 'Panic mode removed'],
  '1.1.547': ['2026-12-17', 'feature', 'Network scanning runs as scan jobs', 'netjobs.jpg'],
  '1.1.546': ['2026-12-16', 'update', 'Automation holds Jobs, Workflows and Scripts'],
  '1.1.545': ['2026-12-16', 'update', 'Drop-down lists open joined to their box'],
  '1.1.544': ['2026-12-16', 'feature', 'Jobs: steps on a schedule, like scheduled tasks', 'jobs.jpg'],
  '1.1.543': ['2026-12-14', 'fix', 'The sign-in background keeps moving'],
  '1.1.542': ['2026-12-13', 'update', 'Access for a set time is removed'],
  '1.1.540': ['2026-12-12', 'feature', 'Device policies: settings by group of computers', 'policies.jpg'],
  '1.1.539': ['2026-12-12', 'feature', 'Groups for computers, with a level for each role', 'groups.jpg'],
  '1.1.538': ['2026-12-12', 'feature', 'Fields on computers', 'fields.jpg'],
  '1.1.537': ['2026-12-12', 'feature', 'Devices: reject and decommission', 'decommission.jpg'],
  '1.1.536': ['2026-12-12', 'feature', 'Sensors: Map and Charts views', 'sensorviews.jpg'],
  '1.1.535': ['2026-12-12', 'feature', 'Roles and people: a page of its own', 'peoplepage.jpg'],
  '1.1.534': ['2026-12-12', 'feature', 'Company sign-in, account by account', 'signwith.jpg'],
  '1.1.533': ['2026-12-12', 'feature', 'Microsoft cloud: sign in in the browser, or set it up yourself', 'cloudmanual.jpg'],
  '1.1.532': ['2026-12-12', 'update', 'Microsoft cloud: a new Connect card', 'cloudconnect.jpg'],
  '1.1.531': ['2026-12-12', 'feature', 'Welcome back, by name'],
  '1.1.530': ['2026-12-12', 'fix', 'Lab icons keep their shape'],
  '1.1.529': ['2026-12-11', 'update', 'A simpler opening screen', 'opening.jpg'],
  '1.1.528': ['2026-12-11', 'fix', 'Security fixes for the client and the server'],
  '1.1.527': ['2026-12-11', 'feature', 'Sign in with Microsoft 365 or Google', 'companysignin.jpg'],
  '1.1.526': ['2026-12-10', 'update', 'Runs on .NET 11'],
  '1.1.525': ['2026-12-09', 'fix', 'Links: no address bar on the pictures'],
  '1.1.524': ['2026-12-09', 'feature', 'Links: six new views, one button to pick them', 'linkviews.jpg'],
  '1.1.523': ['2026-12-08', 'feature', 'Roles: levels for each area, and New role from a template', 'newrole.jpg'],
  '1.1.522': ['2026-12-08', 'feature', 'Sensors: a list down the left, and pick what a card shows', 'sensorcard.jpg'],
  '1.1.521': ['2026-12-08', 'feature', 'The side panel as a flyout', 'flyout.jpg'],
  '1.1.520': ['2026-12-08', 'update', 'Links: a new banner, checks under the groups'],
  '1.1.519': ['2026-12-08', 'update', 'Sign-in: no line under the name'],
  '1.1.518': ['2026-12-07', 'feature', 'Link cards with the figures you pick', 'linkcards.jpg'],
  '1.1.517': ['2026-12-07', 'feature', 'What needs you, by your name'],
  '1.1.516': ['2026-12-07', 'fix', 'Banner: Christmas snow follows the weather'],
  '1.1.515': ['2026-12-07', 'update', 'Top bar: Lab console in plain words'],
  '1.1.514': ['2026-12-07', 'feature', 'Panic mode', 'panic.jpg'],
  '1.1.513': ['2026-12-07', 'feature', 'Your role, and what it lets you do', 'myrole.jpg'],
  '1.1.512': ['2026-12-07', 'update', 'Controls: one box for choices, click to copy'],
  '1.1.511': ['2026-12-06', 'fix', 'Banner: smooth rain again'],
  '1.1.510': ['2026-12-06', 'fix', 'Banner: no snow while it rains'],
  '1.1.509': ['2026-12-05', 'update', 'Devices: a recovery file for the server'],
  '1.1.508': ['2026-12-05', 'update', 'Client: a second service keeps it running'],
  '1.1.507': ['2026-12-05', 'update', 'Alerts: sign-ins, actions, many commands'],
  '1.1.506': ['2026-12-05', 'update', 'Devices: block the network of a computer'],
  '1.1.505': ['2026-12-05', 'update', 'Devices: watched programs'],
  '1.1.504': ['2026-12-04', 'update', 'Alerts: a banner until acknowledged'],
  '1.1.503': ['2026-12-04', 'fix', 'Banner: less work while it snows'],
  '1.1.502': ['2026-12-04', 'update', 'Opening screen: a wall of squares'],
  '1.1.501': ['2026-12-04', 'fix', 'Opening screen: a smaller window'],
  '1.1.500': ['2026-12-04', 'update', 'Opening screen: the map window'],
  '1.1.499': ['2026-12-03', 'fix', 'Sign-in: a setup code, and five more security fixes'],
  '1.1.498': ['2026-12-03', 'fix', 'Banner: no more black banner after starting'],
  '1.1.497': ['2026-12-02', 'fix', 'Links: Hide and Edit work on the first click'],
  '1.1.496': ['2026-12-02', 'update', 'Links: a new Edit link window'],
  '1.1.495': ['2026-12-02', 'feature', 'Network: open what a device serves'],
  '1.1.494': ['2026-12-02', 'update', 'Search: a preview, and no more ovals'],
  '1.1.493': ['2026-12-02', 'update', 'Sync: grids, and a check for Entra sync'],
  '1.1.492': ['2026-12-02', 'update', 'Lists come a page at a time'],
  '1.1.491': ['2026-12-02', 'update', 'Network: one line until it scans'],
  '1.1.490': ['2026-12-01', 'fix', 'Network: a hovered device keeps its colour'],
  '1.1.489': ['2026-12-01', 'update', 'Settings: Network, redone'],
  '1.1.488': ['2026-12-01', 'update', 'Network: Reset'],
  '1.1.487': ['2026-12-01', 'update', 'Network: the scan as a beam'],
  '1.1.486': ['2026-12-01', 'update', 'Opening screen: back to the flask window'],
  '1.1.485': ['2026-12-01', 'update', 'Opening screen: the sign-in card'],
  '1.1.484': ['2026-12-01', 'fix', 'Links: Hide works at once'],
  '1.1.483': ['2026-12-01', 'fix', 'Notifications: the real Discord logo'],
  '1.1.482': ['2026-12-01', 'update', 'Settings: notification channels in a grid'],
  '1.1.481': ['2026-12-01', 'update', 'Alerts: Send to, severity, and New alert on one screen'],
  '1.1.480': ['2026-12-01', 'fix', 'Overview: no bright line around the banner'],
  '1.1.479': ['2026-12-01', 'update', 'Alerts: change and add alert types on the Alerts page'],
  '1.1.478': ['2026-12-01', 'update', 'Alerts: a filter bar on the table'],
  '1.1.477': ['2026-12-01', 'update', 'Alerts: areas down the left'],
  '1.1.476': ['2026-11-29', 'update', 'Admin portals: icons from the sites, and one way to add'],
  '1.1.475': ['2026-11-29', 'fix', 'Updates: shown only to people who can install them'],
  '1.1.474': ['2026-11-29', 'feature', 'Links: groups down the left, and Select to change several'],
  '1.1.473': ['2026-11-29', 'fix', 'Links: room under the filter bar'],
  '1.1.472': ['2026-11-29', 'update', 'Links: new cards, and the buttons beside the tabs'],
  '1.1.471': ['2026-11-29', 'fix', 'The banner on narrow windows'],
  '1.1.470': ['2026-11-29', 'update', 'The banner zooms out on smaller windows'],
  '1.1.469': ['2026-11-29', 'fix', 'No bare hill on the banner'],
  '1.1.468': ['2026-11-29', 'update', 'New trees on the banner'],
  '1.1.467': ['2026-11-29', 'update', 'Banners drawn as pictures'],
  '1.1.466': ['2026-11-28', 'feature', 'Files, registry, drives and screenshots', 'files.jpg'],
  '1.1.465': ['2026-11-28', 'fix', 'Updates that install once'],
  '1.1.464': ['2026-11-28', 'fix', 'A steady panel between computers'],
  '1.1.463': ['2026-11-28', 'fix', 'Tabs that stay put'],
  '1.1.462': ['2026-11-28', 'feature', 'An event log on a computer', 'events.jpg'],
  '1.1.461': ['2026-11-28', 'feature', 'A command line on a computer', 'shell.jpg'],
  '1.1.460': ['2026-11-28', 'feature', 'Tools on a computer: processes and services', 'tools.jpg'],
  '1.1.459': ['2026-11-28', 'feature', 'Computer tiers: who can work on which computers', 'tiers.jpg'],
  '1.1.458': ['2026-11-28', 'feature', 'The domain in the client window'],
  '1.1.457': ['2026-11-28', 'feature', 'The client window on one page'],
  '1.1.456': ['2026-11-28', 'fix', 'No notification after Check in now'],
  '1.1.455': ['2026-11-28', 'feature', 'A Client tab in the client window'],
  '1.1.454': ['2026-11-28', 'feature', 'Type the domain with your username'],
  '1.1.453': ['2026-11-28', 'feature', 'An Activity tab on each computer'],
  '1.1.452': ['2026-11-28', 'fix', 'White banner text by day, and client activity by day'],
  '1.1.451': ['2026-11-28', 'feature', 'One line of text on the Overview banner'],
  '1.1.450': ['2026-11-28', 'fix', 'Client updates no longer wait for the tray icon'],
  '1.1.448': ['2026-11-28', 'fix', 'A failed client update keeps the old client'],
  '1.1.447': ['2026-11-28', 'feature', 'See which computers have the client'],
  '1.1.446': ['2026-11-28', 'fix', 'Deploy GPO: fingerprint and retries'],
  '1.1.445': ['2026-11-28', 'fix', 'The client update that removed the client'],
  '1.1.444': ['2026-11-27', 'fix', 'The client installs on Windows Server 2016'],
  '1.1.443': ['2026-11-27', 'update', 'Simpler monster settings'],
  '1.1.442': ['2026-11-27', 'update', 'Less code behind the pages'],
  '1.1.441': ['2026-11-27', 'fix', 'Links and Sensors line up with their banner again'],
  '1.1.440': ['2026-11-27', 'fix', 'The banner goes by sunrise and sunset'],
  '1.1.439': ['2026-11-27', 'update', 'The client download knows its server'],
  '1.1.438': ['2026-11-27', 'feature', 'A Banner page in Settings'],
  '1.1.437': ['2026-11-27', 'fix', 'The client connects only over https'],
  '1.1.436': ['2026-11-27', 'fix', 'A quiet hang-up in the client'],
  '1.1.435': ['2026-11-27', 'fix', 'A safer Windows client'],
  '1.1.434': ['2026-11-27', 'feature', 'The time and the weather on the banner'],
  '1.1.433': ['2026-11-27', 'feature', 'A dashboard of your own on Overview'],
  '1.1.432': ['2026-11-27', 'fix', 'No gap at the banner edge'],
  '1.1.431': ['2026-11-27', 'fix', 'No jumping trees on resize'],
  '1.1.430': ['2026-11-27', 'fix', 'The banner chip is the time alone'],
  '1.1.429': ['2026-11-27', 'fix', 'A much lighter banner'],
  '1.1.428': ['2026-11-27', 'fix', 'Real sign-ins only'],
  '1.1.427': ['2026-11-27', 'fix', 'Christmas waits for December'],
  '1.1.426': ['2026-11-26', 'fix', 'A lighter banner'],
  '1.1.425': ['2026-11-25', 'fix', 'The client window keeps its place'],
  '1.1.424': ['2026-11-25', 'feature', 'Sunrise, colours and wind'],
  '1.1.423': ['2026-11-25', 'feature', 'Weather on the banner'],
  '1.1.422': ['2026-11-25', 'fix', 'The banner sky window closes'],
  '1.1.421': ['2026-11-25', 'feature', 'Set the banner sky'],
  '1.1.420': ['2026-11-25', 'update', 'A smoother, wider banner'],
  '1.1.419': ['2026-11-25', 'update', 'Nessie watches the monster'],
  '1.1.418': ['2026-11-25', 'update', 'A new Nessie'],
  '1.1.417': ['2026-11-25', 'update', 'Day and night on the banner'],
  '1.1.416': ['2026-11-25', 'update', 'Each monster moves its own way'],
  '1.1.415': ['2026-11-25', 'update', 'A shaggy monster that lopes'],
  '1.1.414': ['2026-11-25', 'update', 'Monsters and Christmas on the banner'],
  '1.1.413': ['2026-11-25', 'update', 'Halloween on the banner'],
  '1.1.412': ['2026-11-25', 'update', 'Setup looks like the client'],
  '1.1.411': ['2026-11-25', 'update', 'The client Activity reads like a log'],
  '1.1.410': ['2026-11-24', 'update', 'A check-in every 5 minutes, and Ask IT for help opens at once'],
  '1.1.409': ['2026-11-24', 'fix', 'Ask IT for help reaches the server'],
  '1.1.408': ['2026-11-24', 'fix', 'No haze over the lake under the moon'],
  '1.1.407': ['2026-11-24', 'update', 'A darker, calmer lake and no cloud under the moon'],
  '1.1.406': ['2026-11-24', 'fix', 'Check in now works, and the client window fits every screen'],
  '1.1.405': ['2026-11-24', 'feature', 'A new client window, and Ask IT for help'],
  '1.1.404': ['2026-11-24', 'update', 'A faster shooting star, never in the same place'],
  '1.1.403': ['2026-11-24', 'update', 'Taller pines here and there on every banner'],
  '1.1.402': ['2026-11-24', 'update', 'Windows look like the sign-in card'],
  '1.1.401': ['2026-11-24', 'update', 'Softer moonlight on the water, and a purple DEV tag'],
  '1.1.400': ['2026-11-24', 'update', 'One night scene on every banner, and purple for new installs'],
  '1.1.399': ['2026-11-24', 'update', 'Pages line up with their banner, and smaller buttons on it'],
  '1.1.398': ['2026-11-24', 'feature', 'The Overview banner on every page'],
  '1.1.397': ['2026-11-24', 'update', 'A fainter glow around the moon on Overview'],
  '1.1.396': ['2026-11-24', 'fix', 'Toasts: the time line no longer jumps when you point at one'],
  '1.1.395': ['2026-11-24', 'update', 'A smaller flask in the update window and the opening screen'],
  '1.1.394': ['2026-11-24', 'update', 'A softer moon on the Overview banner'],
  '1.1.393': ['2026-11-24', 'feature', 'A new banner on Overview'],
  '1.1.392': ['2026-11-23', 'update', 'The notice says Rabbid Lab is for domains of any size'],
  '1.1.391': ['2026-11-23', 'update', 'Sign-in page: signing in pops instead of dropping'],
  '1.1.390': ['2026-11-23', 'update', 'Sign-in page: the domain lists a touch darker'],
  '1.1.389': ['2026-11-23', 'update', 'Sign-in page: the domain lists open under their box, a shade lighter'],
  '1.1.388': ['2026-11-23', 'update', 'Sign-in page: a flat icon above Welcome back'],
  '1.1.387': ['2026-11-23', 'update', 'Sign-in page: the Where you sign in window pops in and keeps the look of the card'],
  '1.1.386': ['2026-11-23', 'update', 'Sign-in page: Change opens a Where you sign in window, and the form sits in the middle'],
  '1.1.385': ['2026-11-23', 'update', 'Sign-in page: the card turns into the Use at your own risk notice'],
  '1.1.384': ['2026-11-23', 'update', 'Sign-in page: the name of each box sits on its top line'],
  '1.1.383': ['2026-11-23', 'update', 'Sign-in page: Black glass is the card style now'],
  '1.1.382': ['2026-11-23', 'feature', 'Connected apps: connect an app and give access from Active Directory groups'],
  '1.1.381': ['2026-11-23', 'feature', 'Lifecycle page, workflows on a date, and what Rabbid Lab gave each user'],
  '1.1.380': ['2026-11-23', 'feature', 'Service account: Delegated or Domain admin, sign-in test, fixes and an alert'],
  '1.1.379': ['2026-11-23', 'fix', 'Dev: Skip MFA works from any computer'],
  '1.1.378': ['2026-11-23', 'feature', 'Microsoft cloud: Entra ID, Exchange, Microsoft 365 and Azure', 'cloud.jpg'],
  '1.1.377': ['2026-11-23', 'fix', 'Computers reconnect by themselves after a certificate change'],
  '1.1.376': ['2026-11-23', 'feature', 'Roles and people in tabs, with roles by tier', 'roles-a.jpg'],
  '1.1.375': ['2026-11-23', 'feature', 'Admin portals, and links for a role or only you', 'links-d.jpg'],
  '1.1.374': ['2026-11-23', 'fix', 'Sign-in no longer jumps with Caps Lock on'],
  '1.1.373': ['2026-11-22', 'fix', 'Updates no longer cut computers off'],
  '1.1.372': ['2026-11-22', 'feature', 'Roles in tiers, with every assignment in one list', 'roles.jpg'],
  '1.1.371': ['2026-11-22', 'feature', 'Every alert in one list', 'alertlist.jpg'],
  '1.1.370': ['2026-11-22', 'update', 'Roles and people moves into Settings'],
  '1.1.369': ['2026-11-22', 'update', 'Workflows gets its own page'],
  '1.1.368': ['2026-11-22', 'fix', 'Network scans never wait on one device'],
  '1.1.367': ['2026-11-22', 'fix', 'Network identifies devices as it finds them'],
  '1.1.366': ['2026-11-22', 'fix', 'Pinned columns stay put'],
  '1.1.365': ['2026-11-22', 'feature', 'Ctrl+K search, and keyboard shortcuts of your own', 'search.jpg'],
  '1.1.364': ['2026-11-22', 'fix', 'A calmer Network scan'],
  '1.1.363': ['2026-11-22', 'fix', 'Network colours, and what a scan is working on'],
  '1.1.362': ['2026-11-22', 'feature', 'Network: address strips above the list', 'strips.jpg'],
  '1.1.361': ['2026-11-22', 'feature', 'Network: everything on your network, found and identified', 'network.jpg'],
  '1.1.360': ['2026-11-22', 'update', 'Servers and PCs read through the client'],
  '1.1.359': ['2026-11-22', 'feature', 'Security settings on every computer, with a Current column', 'computers.jpg'],
  '1.1.358': ['2026-11-22', 'feature', 'Security settings on each DC', 'hardening.jpg'],
  '1.1.357': ['2026-11-22', 'feature', 'AD security alerts, with conditions of your own', 'adalerts.jpg'],
  '1.1.356': ['2026-11-22', 'feature', 'Alerts for anything that can happen', 'alerts.jpg'],
  '1.1.355': ['2026-11-22', 'update', 'Sign-in warns when a VPN or DNS blocks the domain'],
  '1.1.354': ['2026-11-22', 'fix', 'Screenshots on the news cards again'],
  '1.1.353': ['2026-11-22', 'update', 'Inactivity goes to the sign-in page'],
  '1.1.352': ['2026-11-22', 'feature', 'People workflows', 'workflows.jpg'],
  '1.1.351': ['2026-11-22', 'feature', 'Print queues, job history and Print jobs', 'printq.jpg'],
  '1.1.350': ['2026-11-22', 'feature', 'Offboarding in three stages', 'offboard.jpg'],
  '1.1.349': ['2026-11-22', 'update', 'Loading placeholders that follow the theme'],
  '1.1.348': ['2026-11-22', 'feature', 'AD audit with old and new values, and a History tab', 'audit.jpg'],
  '1.1.347': ['2026-11-22', 'feature', 'Undo for Active Directory changes', 'undo.jpg'],
  '1.1.346': ['2026-11-22', 'feature', 'Activity report: summary, print preview and email', 'report.jpg'],
  '1.1.345': ['2026-11-22', 'fix', 'Check for updates back after 3 seconds'],
  '1.1.344': ['2026-11-22', 'fix', 'Toasts leave on time, even in another tab'],
  '1.1.343': ['2026-11-22', 'fix', 'No more pile of Up to date toasts'],
  '1.1.342': ['2026-11-22', 'fix', 'The notice opens before you sign in'],
  '1.1.341': ['2026-11-22', 'fix', 'No Up to date pill on the sign-in card'],
  '1.1.340': ['2026-11-22', 'feature', 'Use at your own risk, read to the end before the first sign-in'],
  '1.1.339': ['2026-11-22', 'feature', 'Lock in place, and reconnect when the server drops'],
  '1.1.338': ['2026-11-22', 'fix', 'The background holds still while you resize'],
  '1.1.337': ['2026-11-22', 'update', 'A steady update window in glass'],
  '1.1.336': ['2026-11-22', 'fix', 'No white box around windows'],
  '1.1.335': ['2026-11-22', 'update', 'From sign-in to the console on one background'],
  '1.1.334': ['2026-11-22', 'feature', 'A glass opening screen with each read'],
  '1.1.333': ['2026-11-22', 'feature', 'A style engine, a glass sign-in card and System'],
  '1.1.332': ['2026-11-22', 'feature', 'Toasts stack, with all their options in Appearance'],
  '1.1.331': ['2026-11-22', 'fix', 'No flash of the console frame on reload'],
  '1.1.330': ['2026-11-22', 'fix', 'The sign-in update pill holds still'],
  '1.1.329': ['2026-11-22', 'feature', 'Every page refreshes itself'],
  '1.1.328': ['2026-11-22', 'fix', 'Sync updates by itself and reads plainly'],
  '1.1.327': ['2026-11-21', 'update', 'A larger News & Changelog heading'],
  '1.1.326': ['2026-11-21', 'update', 'A quiet scroll bar and a news divider'],
  '1.1.325': ['2026-11-21', 'update', 'Nothing to sync, and real screenshots'],
  '1.1.324': ['2026-11-21', 'update', 'The sync flask fills'],
  '1.1.323': ['2026-11-21', 'update', 'Change list, smaller sign-in, calmer loading'],
  '1.1.322': ['2026-11-21', 'fix', 'Only the page scrolls'],
  '1.1.321': ['2026-11-21', 'update', 'News cards and a timeline'],
  '1.1.320': ['2026-11-21', 'feature', 'A Sync page under Directory', 'sync.jpg'],
  '1.1.319': ['2026-11-21', 'update', 'Hints show at once'],
  '1.1.318': ['2026-11-21', 'fix', 'Refresh skips the flask screen'],
  '1.1.317': ['2026-11-21', 'update', 'Calmer signed-out note'],
  '1.1.316': ['2026-11-21', 'fix', 'Sign-in page stops jumping'],
  '1.1.315': ['2026-11-21', 'update', 'Two-part Background button'],
  '1.1.314': ['2026-11-21', 'feature', 'Sign-in lock for wrong passwords'],
  '1.1.313': ['2026-11-21', 'fix', 'Sign-in fixes and safer sign-out'],
  '1.1.312': ['2026-11-21', 'feature', 'Pick a background at sign-in'],
  '1.1.311': ['2026-11-21', 'update', 'Updates pill in the top bar'],
  '1.1.310': ['2026-11-21', 'fix', 'No empty strip on short pages'],
  '1.1.309': ['2026-11-21', 'update', 'Lighter time on sign-in'],
  '1.1.308': ['2026-11-21', 'update', 'Smaller sign-in boxes'],
  '1.1.307': ['2026-11-21', 'feature', 'A new sign-in form'],
  '1.1.306': ['2026-11-21', 'fix', 'Backgrounds match on every screen'],
  '1.1.305': ['2026-11-21', 'update', 'Day bar always on the left'],
  '1.1.304': ['2026-11-20', 'feature', 'Six themes to pick from'],
  '1.1.303': ['2026-11-20', 'update', 'Fizz returns, Ink goes'],
  '1.1.302': ['2026-11-20', 'feature', 'Starfield, Embers and Ink backgrounds'],
  '1.1.301': ['2026-11-20'],
  '1.1.300': ['2026-11-20'],
  '1.1.299': ['2026-11-20'],
  '1.1.298': ['2026-11-20'],
  '1.1.297': ['2026-11-20'],
  '1.1.296': ['2026-11-20'],
  '1.1.295': ['2026-11-20'],
  '1.1.294': ['2026-11-20'],
  '1.1.293': ['2026-11-20'],
  '1.1.292': ['2026-11-20'],
  '1.1.291': ['2026-11-20'],
  '1.1.290': ['2026-11-19'],
  '1.1.289': ['2026-11-19'],
  '1.1.288': ['2026-11-19'],
  '1.1.287': ['2026-11-19'],
  '1.1.286': ['2026-11-19'],
  '1.1.285': ['2026-11-19'],
  '1.1.284': ['2026-11-19'],
  '1.1.283': ['2026-11-19'],
  '1.1.282': ['2026-11-19'],
  '1.1.281': ['2026-11-19'],
  '1.1.280': ['2026-11-19'],
  '1.1.279': ['2026-11-19'],
  '1.1.278': ['2026-11-19'],
  '1.1.277': ['2026-11-19'],
  '1.1.276': ['2026-11-19'],
  '1.1.275': ['2026-11-19'],
  '1.1.274': ['2026-11-19'],
  '1.1.273': ['2026-11-19'],
  '1.1.272': ['2026-11-19'],
  '1.1.271': ['2026-11-19'],
  '1.1.270': ['2026-11-19'],
  '1.1.269': ['2026-11-19'],
  '1.1.268': ['2026-11-19'],
  '1.1.267': ['2026-11-19'],
  '1.1.266': ['2026-11-19'],
  '1.1.265': ['2026-11-19'],
  '1.1.264': ['2026-11-19'],
  '1.1.263': ['2026-11-19'],
  '1.1.262': ['2026-11-19'],
  '1.1.261': ['2026-11-19'],
  '1.1.260': ['2026-11-19'],
  '1.1.259': ['2026-11-19'],
  '1.1.258': ['2026-11-19'],
  '1.1.257': ['2026-11-19'],
  '1.1.256': ['2026-11-19'],
  '1.1.255': ['2026-11-19'],
  '1.1.254': ['2026-11-19'],
  '1.1.253': ['2026-11-19'],
  '1.1.252': ['2026-11-18'],
  '1.1.251': ['2026-11-18'],
  '1.1.250': ['2026-11-18'],
  '1.1.249': ['2026-11-18'],
  '1.1.248': ['2026-11-18'],
  '1.1.247': ['2026-11-18'],
  '1.1.246': ['2026-11-18'],
  '1.1.245': ['2026-11-18'],
  '1.1.244': ['2026-11-17'],
  '1.1.243': ['2026-11-17'],
  '1.1.242': ['2026-11-16'],
  '1.1.241': ['2026-11-16'],
  '1.1.240': ['2026-11-16'],
  '1.1.239': ['2026-11-16'],
  '1.1.238': ['2026-11-16'],
  '1.1.237': ['2026-11-16'],
  '1.1.236': ['2026-11-16'],
  '1.1.235': ['2026-11-16'],
  '1.1.234': ['2026-11-16'],
  '1.1.233': ['2026-11-16'],
  '1.1.232': ['2026-11-16'],
  '1.1.231': ['2026-11-16'],
  '1.1.230': ['2026-11-16'],
  '1.1.229': ['2026-11-16'],
  '1.1.228': ['2026-11-16'],
  '1.1.227': ['2026-11-16'],
  '1.1.226': ['2026-11-16'],
  '1.1.225': ['2026-11-16'],
  '1.1.224': ['2026-11-16'],
  '1.1.223': ['2026-11-16'],
  '1.1.222': ['2026-11-16'],
  '1.1.221': ['2026-11-16'],
  '1.1.220': ['2026-11-16'],
  '1.1.219': ['2026-11-16'],
  '1.1.218': ['2026-11-16'],
  '1.1.217': ['2026-11-16'],
  '1.1.216': ['2026-11-16'],
  '1.1.215': ['2026-11-16'],
  '1.1.214': ['2026-11-16'],
  '1.1.213': ['2026-11-16'],
  '1.1.212': ['2026-11-16'],
  '1.1.211': ['2026-11-16'],
  '1.1.210': ['2026-11-15'],
  '1.1.209': ['2026-11-15'],
  '1.1.208': ['2026-11-15'],
  '1.1.207': ['2026-11-15'],
  '1.1.206': ['2026-11-15'],
  '1.1.205': ['2026-11-15'],
  '1.1.204': ['2026-11-15'],
  '1.1.203': ['2026-11-15'],
  '1.1.202': ['2026-11-15'],
  '1.1.201': ['2026-11-15'],
  '1.1.200': ['2026-11-15'],
  '1.1.199': ['2026-11-15'],
  '1.1.198': ['2026-11-15'],
  '1.1.197': ['2026-11-15'],
  '1.1.196': ['2026-11-15'],
  '1.1.195': ['2026-11-15'],
  '1.1.194': ['2026-11-15'],
  '1.1.193': ['2026-11-15'],
  '1.1.192': ['2026-11-15'],
  '1.1.191': ['2026-11-15'],
  '1.1.190': ['2026-11-15'],
  '1.1.189': ['2026-11-15'],
  '1.1.188': ['2026-11-15'],
  '1.1.187': ['2026-11-15'],
  '1.1.186': ['2026-11-15'],
  '1.1.185': ['2026-11-15'],
  '1.1.184': ['2026-11-15'],
  '1.1.183': ['2026-11-15'],
  '1.1.182': ['2026-11-15'],
  '1.1.181': ['2026-11-15'],
  '1.1.180': ['2026-11-15'],
  '1.1.179': ['2026-11-15'],
  '1.1.178': ['2026-11-15'],
  '1.1.177': ['2026-11-15'],
  '1.1.176': ['2026-11-15'],
  '1.1.175': ['2026-11-15'],
  '1.1.174': ['2026-11-15'],
  '1.1.173': ['2026-11-14'],
  '1.1.172': ['2026-11-14'],
  '1.1.171': ['2026-11-14'],
  '1.1.170': ['2026-11-14'],
  '1.1.169': ['2026-11-14'],
  '1.1.168': ['2026-11-14'],
  '1.1.167': ['2026-11-14'],
  '1.1.166': ['2026-11-14'],
  '1.1.165': ['2026-11-14'],
  '1.1.164': ['2026-11-14'],
  '1.1.163': ['2026-11-14'],
  '1.1.162': ['2026-11-14'],
  '1.1.161': ['2026-11-14'],
  '1.1.160': ['2026-11-14'],
  '1.1.159': ['2026-11-14'],
  '1.1.158': ['2026-11-14'],
  '1.1.157': ['2026-11-14'],
  '1.1.156': ['2026-11-14'],
  '1.1.155': ['2026-11-14'],
  '1.1.154': ['2026-11-14'],
  '1.1.153': ['2026-11-14'],
  '1.1.152': ['2026-11-14'],
  '1.1.151': ['2026-11-14'],
  '1.1.150': ['2026-11-14'],
  '1.1.149': ['2026-11-14'],
  '1.1.148': ['2026-11-14'],
  '1.1.147': ['2026-11-14'],
  '1.1.146': ['2026-11-14'],
  '1.1.145': ['2026-11-13'],
  '1.1.144': ['2026-11-13'],
  '1.1.143': ['2026-11-13'],
  '1.1.142': ['2026-11-13'],
  '1.1.141': ['2026-11-13'],
  '1.1.140': ['2026-11-13'],
  '1.1.139': ['2026-11-13'],
  '1.1.138': ['2026-11-13'],
  '1.1.137': ['2026-11-13'],
  '1.1.136': ['2026-11-13'],
  '1.1.135': ['2026-11-13'],
  '1.1.134': ['2026-11-13'],
  '1.1.133': ['2026-11-13'],
  '1.1.132': ['2026-11-13'],
  '1.1.131': ['2026-11-13'],
  '1.1.130': ['2026-11-13'],
  '1.1.129': ['2026-11-13'],
  '1.1.128': ['2026-11-13'],
  '1.1.127': ['2026-11-13'],
  '1.1.126': ['2026-11-13'],
  '1.1.125': ['2026-11-13'],
  '1.1.124': ['2026-11-13'],
  '1.1.123': ['2026-11-13'],
  '1.1.122': ['2026-11-13'],
  '1.1.121': ['2026-11-13'],
  '1.1.120': ['2026-11-13'],
  '1.1.119': ['2026-11-13'],
  '1.1.118': ['2026-11-13'],
  '1.1.117': ['2026-11-13'],
  '1.1.116': ['2026-11-13'],
  '1.1.115': ['2026-11-13'],
  '1.1.114': ['2026-11-13'],
  '1.1.113': ['2026-11-12'],
  '1.1.112': ['2026-11-12'],
  '1.1.111': ['2026-11-12'],
  '1.1.110': ['2026-11-12'],
  '1.1.109': ['2026-11-12'],
  '1.1.108': ['2026-11-12'],
  '1.1.107': ['2026-11-12'],
  '1.1.106': ['2026-11-12'],
  '1.1.105': ['2026-11-12'],
  '1.1.104': ['2026-11-12'],
  '1.1.103': ['2026-11-12'],
  '1.1.102': ['2026-11-12'],
  '1.1.101': ['2026-11-12'],
  '1.1.100': ['2026-11-12'],
  '1.1.99': ['2026-11-12'],
  '1.1.98': ['2026-11-12'],
  '1.1.97': ['2026-11-12'],
  '1.1.96': ['2026-11-12'],
  '1.1.95': ['2026-11-12'],
  '1.1.94': ['2026-11-12'],
  '1.1.93': ['2026-11-12'],
  '1.1.92': ['2026-11-12'],
  '1.1.91': ['2026-11-12'],
  '1.1.90': ['2026-11-12'],
  '1.1.89': ['2026-11-12'],
  '1.1.88': ['2026-11-12'],
  '1.1.87': ['2026-11-12'],
  '1.1.86': ['2026-11-12'],
  '1.1.85': ['2026-11-12'],
  '1.1.84': ['2026-11-12'],
  '1.1.83': ['2026-11-12'],
  '1.1.82': ['2026-11-12'],
  '1.1.81': ['2026-11-12'],
  '1.1.80': ['2026-11-12'],
  '1.1.79': ['2026-11-12'],
  '1.1.78': ['2026-11-12'],
  '1.1.77': ['2026-11-12'],
  '1.1.76': ['2026-11-12'],
  '1.1.75': ['2026-11-12'],
  '1.1.74': ['2026-11-12'],
  '1.1.73': ['2026-11-12'],
  '1.1.72': ['2026-11-12'],
  '1.1.71': ['2026-11-12'],
  '1.1.70': ['2026-11-12'],
  '1.1.69': ['2026-11-12'],
  '1.1.68': ['2026-11-12'],
  '1.1.67': ['2026-11-12'],
  '1.1.66': ['2026-11-12'],
  '1.1.65': ['2026-11-12'],
  '1.1.64': ['2026-11-12'],
  '1.1.63': ['2026-11-12'],
  '1.1.62': ['2026-11-12'],
  '1.1.61': ['2026-11-12'],
  '1.1.60': ['2026-11-12'],
  '1.1.59': ['2026-11-12'],
  '1.1.58': ['2026-11-12'],
  '1.1.57': ['2026-11-12'],
  '1.1.56': ['2026-11-11'],
  '1.1.55': ['2026-11-11'],
  '1.1.54': ['2026-11-11'],
  '1.1.53': ['2026-11-11'],
  '1.1.52': ['2026-11-11'],
  '1.1.51': ['2026-11-11'],
  '1.1.50': ['2026-11-11'],
  '1.1.49': ['2026-11-11'],
  '1.1.48': ['2026-11-11'],
  '1.1.47': ['2026-11-11'],
  '1.1.46': ['2026-11-11'],
  '1.1.45': ['2026-11-11'],
  '1.1.44': ['2026-11-11'],
  '1.1.43': ['2026-11-11'],
  '1.1.42': ['2026-11-11'],
  '1.1.41': ['2026-11-11'],
  '1.1.40': ['2026-11-11'],
  '1.1.39': ['2026-11-11'],
  '1.1.38': ['2026-11-11'],
  '1.1.37': ['2026-11-11'],
  '1.1.36': ['2026-11-11'],
  '1.1.35': ['2026-11-11'],
  '1.1.34': ['2026-11-11'],
  '1.1.33': ['2026-11-11'],
  '1.1.32': ['2026-11-11'],
  '1.1.31': ['2026-11-11'],
  '1.1.30': ['2026-11-11'],
  '1.1.29': ['2026-11-11'],
  '1.1.28': ['2026-11-11'],
  '1.1.27': ['2026-11-11'],
  '1.1.26': ['2026-11-11'],
  '1.1.25': ['2026-11-11'],
  '1.1.24': ['2026-11-11'],
  '1.1.23': ['2026-11-11'],
  '1.1.22': ['2026-11-11'],
  '1.1.21': ['2026-11-11'],
  '1.1.20': ['2026-11-11'],
  '1.1.19': ['2026-11-11'],
  '1.1.18': ['2026-11-11'],
  '1.1.17': ['2026-11-11'],
  '1.1.16': ['2026-11-11'],
  '1.1.15': ['2026-11-11'],
  '1.1.14': ['2026-11-11'],
  '1.1.13': ['2026-11-11'],
  '1.1.12': ['2026-11-11'],
  '1.1.11': ['2026-11-11'],
  '1.1.10': ['2026-11-11'],
  '1.1.9': ['2026-11-11'],
  '1.1.8': ['2026-11-11'],
  '1.1.7': ['2026-11-11'],
  '1.1.6': ['2026-11-11'],
  '1.1.5': ['2026-11-11'],
  '1.1.4': ['2026-11-11'],
  '1.1.3': ['2026-11-11'],
  '1.1.2': ['2026-11-11'],
  '1.1.1': ['2026-11-11'],
  '1.1.0': ['2026-11-11'],
  '1.0.9': ['2026-11-11'],
  '1.0.8': ['2026-11-11'],
  '1.0.7': ['2026-11-11'],
  '1.0.6': ['2026-11-11'],
  '1.0.5': ['2026-11-11'],
  '1.0.4': ['2026-11-11'],
  '1.0.3': ['2026-11-11'],
  '1.0.2': ['2026-11-11'],
  '1.0.1': ['2026-11-11'],
  '1.0.0': ['2026-11-11'],
};
