import {AnswerBuilder} from '../builders/AnswerBuilder';
import {AnswerDestinationType, VoteValue} from '../constants/test-data-constants'
import {JwtHelper} from "../helpers/JwtHelper";
import {APIRequestContext, APIResponse} from "@playwright/test";
import {parseBody} from "../helpers/ParseBody";
import { EnvConfig } from '../config/environment-config';

const BASE_URL = EnvConfig.API_URL;

async function safeParseBody(response: APIResponse) {
    const ct = (response.headers()['content-type'] || '').toLowerCase();

    try {
        const raw = await response.text();

        // If empty body, return null
        if (!raw || raw.trim() === '') {
            return null;
        }

        // If JSON content type, try to parse
        if (ct.includes('application/json')) {
            try {
                return JSON.parse(raw);
            } catch (parseError) {
                console.error('JSON parse error:', parseError);
                console.error('Raw text:', raw);
                return null;
            }
        }

        // Return raw text for non-JSON responses
        return raw;
    } catch (error) {
        console.error('Error reading response body:', error);
        return null;
    }
}

interface CreateAnswerRequest {
    questionId: string;
    questionnaireId: string;
    destinationQuestionId?: string;
    destinationContentId?: string;
    content?: string;
    description?: string;
    answerPrefix?: string;
    priority?: number;
    destinationType?: AnswerDestinationType;
    destinationUrl?: string;
    voteValue?: VoteValue;
}

export async function createSingleAnswer(
    request: any,
    answerRequest: CreateAnswerRequest,
    bearerToken?: string,
) {
    const payload = new AnswerBuilder(answerRequest.questionId, answerRequest.questionnaireId)
        .withDestinationQuestionId(answerRequest.destinationQuestionId)
        .withDestinationContentId(answerRequest.destinationContentId)
        .withContent(answerRequest.content)
        .withDescription(answerRequest.description)
        .withDestinationUrl(answerRequest.destinationUrl)
        .withDestinationType(answerRequest.destinationType)
        .withScore(answerRequest.priority)
        .withVoteValue(answerRequest.voteValue)
        .build();

    const response = await request.post(`${BASE_URL}/api/answers`, {
        data: payload,
        headers: {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${bearerToken ?? JwtHelper.ValidToken}`
        }
    });

    const responseBody = await safeParseBody(response);
    
    return {
        answerPostResponse: response,
        answer: responseBody,
        payload
    }
}

export async function createAnswer(
    request: any,
    questionnaireId: string,
    questionId: string,
    content?: string,
    description?: string,
    priority?: number,
    destinationType?: AnswerDestinationType,
    destinationQuestionId?: string,
    destinationContentId?: string,
    destinationUrl?: string,
) {
    return await createSingleAnswer(request, {
        questionId,
        questionnaireId,
        destinationQuestionId,
        destinationContentId,
        content,
        description,
        priority,
        destinationType,
        destinationUrl
    })
}

export async function getAnswer(
    request: any,
    answerId: string,
    bearerToken?: string,
) {
    const response = await request.get(`${BASE_URL}/api/answers/${answerId}`, {
        headers: {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${bearerToken ?? JwtHelper.ValidToken}`
        }
    });

    const responseBody = await safeParseBody(response);

    return {
        response,
        answer: responseBody
    }
}

export async function listAnswers(
    request: any,
    questionId: string,
    bearerToken?: string,
) {
    const response = await request.get(`${BASE_URL}/api/questions/${questionId}/answers`, {
        headers: {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${bearerToken ?? JwtHelper.ValidToken}`
        }
    });

    const responseBody = await safeParseBody(response);

    return {
        answersGetResponse: response,
        answers: responseBody
    }
}

export async function updateAnswer(
    request: any,
    answerId: string,
    data: any,
    bearerToken?: string,
) {
    const response = await request.put(`${BASE_URL}/api/answers/${answerId}`, {
        data,
        headers: {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${bearerToken ?? JwtHelper.ValidToken}`
        }
    });

    const responseBody = await safeParseBody(response);

    return {
        updatedAnswerPostResponse: response,
        updatedAnswer: responseBody
    }
}

export async function deleteAnswer(
    request: any,
    answerId: string,
    bearerToken?: string,
) {
    const response = await request.delete(`${BASE_URL}/api/answers/${answerId}`, {
        headers: {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${bearerToken ?? JwtHelper.ValidToken}`
        }
    });

    const responseBody = await parseBody(response);

    return {
        deleteAnswerResponse: response,
        deleteAnswerBody: responseBody,
    }
}

export async function createMultiSelectAnswerSet(
    request: APIRequestContext,
    questionnaireId: string,
    questionId: string,
    contentId: string,
    token: string
): Promise<{ responses: APIResponse[] }> {
    const payloads = [
        {
            questionId,
            questionnaireId,
            content: 'Multi option 1',
            destinationType: AnswerDestinationType.CustomContent,
            destinationContentId: contentId
        },
        {
            questionId,
            questionnaireId,
            content: 'Multi option 2',
            destinationType: AnswerDestinationType.CustomContent,
            destinationContentId: contentId
        },
        {
            questionId,
            questionnaireId,
            content: 'Multi option 3',
            destinationType: AnswerDestinationType.CustomContent,
            destinationContentId: contentId
        },
    ];

    const responses: APIResponse[] = [];
    for (const payload of payloads) {
        const { answerPostResponse } = await createSingleAnswer(
            request,
            payload,
            token
        );
        responses.push(answerPostResponse);
    }

    return { responses };
}

export async function createDropdownAnswerSet(
    request: APIRequestContext,
    questionnaireId: string,
    questionId: string,
    contentId: string,
    token: string
): Promise<{ responses: APIResponse[] }> {
    const payloads = [
        {
            questionId,
            questionnaireId,
            content: 'Dropdown option 1',
            destinationType: AnswerDestinationType.CustomContent,
            destinationContentId: contentId
        },
        {
            questionId,
            questionnaireId,
            content: 'Dropdown option 2',
            destinationType: AnswerDestinationType.CustomContent,
            destinationContentId: contentId
        },
    ];

    const responses: APIResponse[] = [];
    for (const payload of payloads) {
        const { answerPostResponse } = await createSingleAnswer(
            request,
            payload,
            token
        );
        responses.push(answerPostResponse);
    }

    return { responses };
}