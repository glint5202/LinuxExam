# Taking an exam

1. **Before the exam.** Obtain the student ZIP, opening password and submission address from your teacher. Extract the entire ZIP to a short local path that you can write to. Keep all files together. Run **student.exe** and select **Check environment**. If the application does not open, run **check-environment.cmd** and send the result to your teacher.
2. **Start.** Read the pre-exam instructions, enter the requested registration details and the opening password, then choose **Start exam**. Your timer starts at first sign-in and continues when you close the application.
3. **Work on a question.** All its parts appear together. Use the answer boxes for explanations and the terminal for practical work. Press Enter to run a command, Tab to complete it, Up/Down for command history, F6 to switch to written answers and F11 to expand or restore the terminal. Questions keep their files separately. The exam clipboard supports copying and pasting within your work.

![English student exam window with the practical terminal](images/student-terminal.png)

4. **Resume.** If an action is waiting to save, read the message to see whether it was applied. Keep the application open. It will retry automatically, or you can select **Retry save**. After an unexpected exit, keep the original directory and its `data` folder and use **Resume attempt** with the same details and password. If time has expired, the application seals the last saved work.
5. **Submit.** Choose **Submit exam** and confirm, or let the time expire. The sealed submission is locked. The receipt shows its location. **Save a copy** saves another verified copy, including when the original attachment has been moved and the original data folder is available.
6. **Deliver the attachment.** Send the **.examanswer** file to the teacher's designated address. Check that it is attached and retain a local copy as instructed. Its filename may include your name or student ID.

The application records exam registration, work, simulated commands, focus changes and time samples. If network time is enabled, the time providers see the source IP. [Privacy and retention](privacy.md)
