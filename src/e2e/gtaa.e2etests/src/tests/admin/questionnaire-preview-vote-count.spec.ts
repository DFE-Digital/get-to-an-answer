import {APIRequestContext, expect, test} from '@playwright/test';
import {JwtHelper} from '../../helpers/JwtHelper';
import {
    goToDesignQuestionnairePageByUrl,
    goToEditResultPagePageByUrl,
    signIn,
} from '../../helpers/admin-test-helper';
import {createQuestionnaire} from '../../test-data-seeder/questionnaire-data';
import {createQuestion} from '../../test-data-seeder/question-data';
import {createSingleAnswer} from '../../test-data-seeder/answer-data';
import {createContent} from '../../test-data-seeder/content-data';
import {expect200HttpStatusCode} from '../../helpers/api-assertions-helper';
import {QuestionnaireNextPreviewPage} from '../../pages/admin/QuestionnaireNextPreviewPage';
import {AnswerDestinationType, QuestionType, VoteValue} from '../../constants/test-data-constants';

const QUESTION_COUNT = 4;

test.describe('Questionnaire preview – vote count results', () => {
    let token: string;
    let questionnaireId: string;

    test.beforeEach(async ({page, request}) => {
        token = JwtHelper.NoRecordsToken();

        const {questionnaire, questionnairePostResponse} = await createQuestionnaire(request, token);
        expect200HttpStatusCode(questionnairePostResponse, 201);
        questionnaireId = questionnaire.id;

        await signIn(page, token);
    });

    // Creates 4 vote questions, each with a Yes and a No answer, chained to the results page
    async function createVoteQuestionsLeadingTo(request: APIRequestContext, contentId: string, withVotes = true) {
        const questions: { id: string }[] = [];
        for (let i = 1; i <= QUESTION_COUNT; i++) {
            const {question, questionPostResponse} = await createQuestion(
                request,
                questionnaireId,
                token,
                `Vote question ${i}`,
                withVotes ? QuestionType.VoteValue : QuestionType.SingleSelect
            );
            expect200HttpStatusCode(questionPostResponse, 201);
            questions.push(question);
        }

        for (let i = 0; i < QUESTION_COUNT; i++) {
            const isLast = i === QUESTION_COUNT - 1;
            const destination = isLast
                ? {destinationType: AnswerDestinationType.CustomContent, destinationContentId: contentId}
                : {destinationType: AnswerDestinationType.Question, destinationQuestionId: questions[i + 1].id};

            for (const [content, voteValue] of [['Yes', VoteValue.Yes], ['No', VoteValue.No]] as const) {
                const {answerPostResponse} = await createSingleAnswer(request, {
                    questionId: questions[i].id,
                    questionnaireId,
                    content,
                    voteValue: withVotes ? voteValue : undefined,
                    ...destination,
                }, token);
                expect200HttpStatusCode(answerPostResponse, 201);
            }
        }
    }

    async function answerQuestions(preview: QuestionnaireNextPreviewPage, labels: ('Yes' | 'No')[]) {
        for (const label of labels) {
            await preview.assertSingleSelectQuestion();
            await preview.selectRadioOptionByLabel(label);
            await preview.clickContinue();
        }
    }

    async function answerAllQuestions(preview: QuestionnaireNextPreviewPage, label: 'Yes' | 'No') {
        await answerQuestions(preview, Array(QUESTION_COUNT).fill(label));
    }

    const resultContentCases: {
        name: string;
        withVotes: boolean;
        labels: ('Yes' | 'No')[];
        expectedContent: string;
        expectedTally?: [number, number];
    }[] = [
        {name: 'Yes majority', withVotes: true, labels: ['Yes', 'Yes', 'Yes', 'No'], expectedContent: 'Yes result content', expectedTally: [3, 1]},
        {name: 'No majority', withVotes: true, labels: ['No', 'No', 'No', 'Yes'], expectedContent: 'No result content', expectedTally: [1, 3]},
        {name: 'tie', withVotes: true, labels: ['Yes', 'Yes', 'No', 'No'], expectedContent: 'No result content', expectedTally: [2, 2]},
        {name: 'no votes', withVotes: false, labels: ['Yes', 'No', 'Yes', 'No'], expectedContent: 'Yes result content'},
    ];

    for (const {name, withVotes, labels, expectedContent, expectedTally} of resultContentCases) {
        test(`Vote count preview – ${name} shows the expected Yes/No result content`, async ({page, request}) => {
            const {content, response} = await createContent(request, {
                questionnaireId,
                title: 'Vote result content',
                content: 'Yes result content',
                noResultContent: 'No result content',
                referenceName: 'vote-result-content',
                showResultsSummary: false,
            }, token);
            expect200HttpStatusCode(response, 201);

            await createVoteQuestionsLeadingTo(request, content.id, withVotes);

            const designQuestionnairePage = await goToDesignQuestionnairePageByUrl(page, questionnaireId);
            const newPage = await designQuestionnairePage.openPreview();
            const preview = await QuestionnaireNextPreviewPage.create(newPage);

            await answerQuestions(preview, labels);

            await expect(preview.resultsPageDescription).toHaveText(expectedContent);
            if (expectedTally) {
                await preview.assertVoteTally(...expectedTally);
            } else {
                await expect(preview.voteTally).toHaveCount(0);
            }
        });
    }

    test('Vote count preview – all Yes shows vote tally and results summary when enabled for the results page', async ({page, request}) => {
        const {content, response} = await createContent(request, {
            questionnaireId,
            title: 'Vote count results with summary',
            content: 'Vote count results with summary content',
            referenceName: 'vote-count-results-with-summary',
            showResultsSummary: false,
        }, token);
        expect200HttpStatusCode(response, 201);

        await createVoteQuestionsLeadingTo(request, content.id);

        // Enable the results summary on the results page first
        const editResultsPagePage = await goToEditResultPagePageByUrl(page, questionnaireId, content.id);
        await editResultsPagePage.tickShowResultsSummary();
        await editResultsPagePage.clickSaveAndContinue();

        const designQuestionnairePage = await goToDesignQuestionnairePageByUrl(page, questionnaireId);
        const newPage = await designQuestionnairePage.openPreview();
        const preview = await QuestionnaireNextPreviewPage.create(newPage);

        await answerAllQuestions(preview, 'Yes');

        await preview.assertVoteTally(QUESTION_COUNT, 0);
        await preview.assertResultsSummaryRowCount(QUESTION_COUNT);
    });

    test('Vote count preview – all No shows vote tally but no results summary when not enabled for the results page', async ({page, request}) => {
        const {content, response} = await createContent(request, {
            questionnaireId,
            title: 'Vote count results without summary',
            content: 'Vote count results without summary content',
            referenceName: 'vote-count-results-without-summary',
            showResultsSummary: false,
        }, token);
        expect200HttpStatusCode(response, 201);

        await createVoteQuestionsLeadingTo(request, content.id);

        const designQuestionnairePage = await goToDesignQuestionnairePageByUrl(page, questionnaireId);
        const newPage = await designQuestionnairePage.openPreview();
        const preview = await QuestionnaireNextPreviewPage.create(newPage);

        await answerAllQuestions(preview, 'No');

        await preview.assertVoteTally(0, QUESTION_COUNT);
        await preview.assertResultsSummaryNotVisible();
    });
});
